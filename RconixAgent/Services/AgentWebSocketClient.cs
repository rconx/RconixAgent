using System;
using System.IO;
using System.Net.Http;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using RconixAgent.Config;
using RconixAgent.Logging;
using RconixAgent.Protocol;
using RconixAgent.Protocol.Models;

namespace RconixAgent.Services;

/// <summary>
/// Manages the WebSocket connection lifecycle: connecting, registering the agent with a CONNECT message,
/// sending/receiving binary protocol messages, and automatic reconnection. All socket work runs on background
/// threads: received messages are handled on the receiving thread, and sends only queue the message for a single
/// sending task, so they never block the caller, such as the main game thread.
/// Each connection is an <see cref="AgentConnection"/>; the work started for it ends with it, so that nothing it
/// queued or requested is sent on a later connection.
/// </summary>
public sealed class AgentWebSocketClient : IAgentRequestSender, IDisposable
{
    /// <summary>
    /// The largest server message accepted; a larger one closes the connection.
    /// </summary>
    internal const int MaxIncomingMessageSize = 256 * 1024;

    private static readonly TimeSpan DefaultReconnectDelay = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan DefaultConnectResponseTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan HandshakeTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan SendTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan CloseTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan DefaultDisconnectTimeout = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan DefaultKeepAliveInterval = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan DefaultKeepAliveTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ConnectFailureWarningInterval = TimeSpan.FromMinutes(5);

    private readonly AgentConfig _config;
    private readonly Func<CancellationToken, Task<ConnectPayload>> _connectPayloadProvider;
    private readonly ILogger _logger;

    private readonly CancellationTokenSource _lifetimeCts = new();
    // Cached so background operations can still observe cancellation after _lifetimeCts is disposed
    private readonly CancellationToken _lifetimeToken;
    // Drained by a single sending task, which serializes the messages and writes them to the socket
    private readonly Channel<OutgoingMessage> _outgoing =
        Channel.CreateUnbounded<OutgoingMessage>(new UnboundedChannelOptions { SingleReader = true });
    private readonly Timer _connectTimer;

    private volatile AgentConnection? _connection;
    // Runtime endpoint only; keep the user's configured bootstrap URL unchanged.
    private Uri? _redirectUri;
    // Set when the server redirects this connection, so the next connection skips the reconnect delay.
    private bool _reconnectImmediately;
    private Action<IAgentConnection, AgentMessage>? _messageHandler;
    private int _messageIdCounter;
    private int _isStarted;
    private int _isDisposed;
    // Failed attempts to connect and register since the agent was last registered, and when the last one was logged
    // as a warning; the others are logged at the debug level, so that an unreachable server does not flood the console
    private int _connectFailures;
    private long _lastConnectFailureWarningAt;

    /// <summary>
    /// The delay before reconnecting once a connection has ended. Only tests change it.
    /// </summary>
    internal TimeSpan ReconnectDelay { get; set; } = DefaultReconnectDelay;

    /// <summary>
    /// How long the server has to answer CONNECT before the connection is closed and reopened. Only tests change it.
    /// </summary>
    internal TimeSpan ConnectResponseTimeout { get; set; } = DefaultConnectResponseTimeout;

    /// <summary>
    /// How long <see cref="SendDisconnect"/> waits for the DISCONNECT message to be sent. Only tests change it.
    /// </summary>
    internal TimeSpan DisconnectTimeout { get; set; } = DefaultDisconnectTimeout;

    /// <summary>
    /// How long the server may stay silent before the agent checks on it with a WebSocket PING. Anything received
    /// counts as hearing from the server, including the PING it sends every 15 seconds once the agent is registered,
    /// so the agent sends none while the server is healthy. Only tests change it.
    /// </summary>
    internal TimeSpan KeepAliveInterval { get; set; } = DefaultKeepAliveInterval;

    /// <summary>
    /// How long the server has to answer that PING before the connection is dropped and reopened; together with
    /// <see cref="KeepAliveInterval"/>, a server silent for 30 seconds is taken as lost. Without it, a connection lost
    /// without a word, e.g. to a network failure, would look open until TCP gives up on it, which takes minutes.
    /// Only tests change it.
    /// </summary>
    internal TimeSpan KeepAliveTimeout { get; set; } = DefaultKeepAliveTimeout;

    /// <summary>
    /// True once the server has accepted the CONNECT message on the current connection.
    /// </summary>
    public bool IsRegistered => RegisteredConnection != null;

    /// <summary>
    /// The current connection once it is registered, otherwise null.
    /// </summary>
    internal AgentConnection? RegisteredConnection =>
        _connection is { IsRegistered: true, IsActive: true } connection ? connection : null;

    /// <summary>
    /// Raised on a background thread once the server has accepted the CONNECT message.
    /// </summary>
    public event EventHandler? Registered;

    /// <summary>
    /// Raised on a background thread when a registered connection is lost.
    /// </summary>
    public event EventHandler? Disconnected;

    public AgentWebSocketClient(
        AgentConfig config,
        Func<CancellationToken, Task<ConnectPayload>> connectPayloadProvider,
        ILogger logger)
    {
        _config = config;
        _connectPayloadProvider = connectPayloadProvider;
        _logger = logger;
        _lifetimeToken = _lifetimeCts.Token;

        _connectTimer = new Timer(state => _ = ConnectAsync(), null, Timeout.Infinite, Timeout.Infinite);
        // Not tied to the lifetime token: the loop ends once Dispose completes the queue
        _ = Task.Run(SendLoopAsync, CancellationToken.None);
    }

    /// <summary>
    /// Starts connecting to the agent server in the background. Server-initiated messages, which have negative IDs, are
    /// passed to the given handler on the receiving thread, together with the connection they were received on, and
    /// only once that connection is registered; responses to the agent's requests, which have positive IDs, complete
    /// those requests instead.
    /// </summary>
    public void Start(Action<IAgentConnection, AgentMessage> messageHandler)
    {
        _messageHandler = messageHandler;
        if (Interlocked.Exchange(ref _isStarted, 1) == 1)
        {
            return;
        }

        ScheduleTimer(_connectTimer, TimeSpan.Zero);
    }

    /// <summary>
    /// Generates next unique positive message ID for client-initiated messages.
    /// </summary>
    internal short NextMessageId()
    {
        int current, next;
        do
        {
            current = _messageIdCounter;
            next = current >= short.MaxValue ? 1 : current + 1;
        }
        while (Interlocked.CompareExchange(ref _messageIdCounter, next, current) != current);

        return (short)next;
    }

    /// <summary>
    /// Opens a new WebSocket connection, registers it and processes incoming messages until disconnected,
    /// then schedules a reconnect.
    /// </summary>
    private async Task ConnectAsync()
    {
        CancellationToken token = _lifetimeToken;
        if (token.IsCancellationRequested)
        {
            return;
        }

        Uri uri = _redirectUri ?? new Uri(_config.ServerUrl);
        ClientWebSocket ws = CreateSocket();
        AgentConnection? connection = null;
        Task registration = Task.CompletedTask;

        try
        {
            _logger.LogDebug("Connecting to the agent server {Uri}", uri);

            using (CancellationTokenSource handshakeCts = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                handshakeCts.CancelAfter(HandshakeTimeout);
                await ws.ConnectAsync(uri, handshakeCts.Token).ConfigureAwait(false);
            }

            _logger.LogDebug("WebSocket connected to {Uri}, registering the agent", uri);
            connection = new AgentConnection(this, ws, token);
            _connection = connection;

            registration = RegisterAsync(connection);
            await ReceiveLoopAsync(connection).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested || connection?.IsActive == false)
        {
            // Client is stopping, or the connection was terminated, which has been logged
        }
        catch (Exception ex)
        {
            LogConnectionFailure(ex, uri, connection);
        }
        finally
        {
            if (connection == null)
            {
                ws.Abort();
                ws.Dispose();
            }
            else
            {
                await EndConnectionAsync(connection, registration).ConfigureAwait(false);
            }
        }

        if (!token.IsCancellationRequested)
        {
            TimeSpan reconnectDelay = _reconnectImmediately ? TimeSpan.Zero : ReconnectDelay;
            _reconnectImmediately = false;
            _logger.LogDebug("Reconnecting in {Seconds}s...", reconnectDelay.TotalSeconds);
            ScheduleTimer(_connectTimer, reconnectDelay);
        }
    }

    /// <summary>
    /// Creates the socket of a new connection. It drops a connection whose server has gone silent, which fails the
    /// receiving loop like any other loss, so that the agent reconnects.
    /// </summary>
    private ClientWebSocket CreateSocket()
    {
        ClientWebSocket ws = new ClientWebSocket();
        ws.Options.KeepAliveInterval = KeepAliveInterval;
        ws.Options.KeepAliveTimeout = KeepAliveTimeout;
        return ws;
    }

    /// <summary>
    /// Logs why a connection could not be opened or was lost: network failures, which are expected from time to time,
    /// without their stack trace below the debug level, and any other failure with it.
    /// </summary>
    private void LogConnectionFailure(Exception ex, Uri uri, AgentConnection? connection)
    {
        if (!IsConnectionFailure(ex))
        {
            _logger.LogError(ex, "Unexpected error on the connection to the agent server {Uri}", uri);
        }
        else if (connection != null)
        {
            _logger.LogExpectedFailure(connection.IsRegistered ? LogLevel.Warning : NextConnectFailureLevel(), ex,
                "Lost the connection to the agent server");
        }
        else if (ex is OperationCanceledException)
        {
            _logger.LogExpectedFailure(NextConnectFailureLevel(), ex,
                "Could not connect to the agent server {Uri}: no response within {Seconds}s, retrying every {RetrySeconds}s",
                uri, HandshakeTimeout.TotalSeconds, ReconnectDelay.TotalSeconds);
        }
        else
        {
            _logger.LogExpectedFailure(NextConnectFailureLevel(), ex,
                "Could not connect to the agent server {Uri}, retrying every {RetrySeconds}s", uri, ReconnectDelay.TotalSeconds);
        }
    }

    /// <summary>
    /// Ends the work of a lost connection (payload collection, the response timeout and queued messages), and reports the loss
    /// of a registered connection.
    /// </summary>
    private async Task EndConnectionAsync(AgentConnection connection, Task registration)
    {
        bool wasRegistered = connection.IsRegistered;
        connection.Terminate();
        Interlocked.CompareExchange(ref _connection, null, connection);
        // Never fails; awaited so that it has stopped using the connection before it is disposed
        await registration.ConfigureAwait(false);
        connection.Dispose();

        _logger.LogDebug("The connection to the agent server has ended");
        if (wasRegistered)
        {
            RaiseEvent(Disconnected, nameof(Disconnected));
        }
    }

    /// <summary>
    /// Sends CONNECT once. A connection whose CONNECT cannot be sent, or is not answered in time, is terminated, so
    /// that it is reopened after the reconnect delay with a freshly gathered payload.
    /// </summary>
    /// <returns>A task that completes once the connection is registered or has ended; it never fails.</returns>
    private async Task RegisterAsync(AgentConnection connection)
    {
        CancellationToken token = connection.Token;
        TimeSpan responseTimeout = ConnectResponseTimeout;

        try
        {
            await SendConnectMessageAsync(connection, token).ConfigureAwait(false);
            // Counted from the moment CONNECT was written, so the wait for the first map to load is not included
            await connection.Registered.WaitAsync(responseTimeout, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // The connection has ended
        }
        catch (TimeoutException ex)
        {
            if (connection.TryExpireRegistration())
            {
                _logger.LogExpectedFailure(NextConnectFailureLevel(), ex,
                    "The agent server did not respond to CONNECT within {Seconds}s, reconnecting", responseTimeout.TotalSeconds);
                connection.Terminate();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to send the CONNECT message, reconnecting");
            connection.Terminate();
        }
    }

    /// <summary>
    /// Gathers the CONNECT payload and sends the CONNECT message on the connection; the payload is gathered for
    /// every connection so that reconnects report the current server state.
    /// </summary>
    /// <returns>A task that completes once the message has been written, or dropped as the connection has ended.</returns>
    private async Task SendConnectMessageAsync(AgentConnection connection, CancellationToken token)
    {
        _logger.LogDebug("Gathering the CONNECT payload; it waits for the first map to load");
        ConnectPayload payload = await _connectPayloadProvider(token).WaitAsync(token).ConfigureAwait(false);

        _logger.LogDebug("Sending the CONNECT message");
        await Enqueue(connection, MessageType.Connect, () =>
        {
            AgentMessage message = AgentMessage.CreateJson(NextMessageId(), MessageType.Connect, payload);
            // Recorded before the message is written, so its response cannot arrive first
            connection.SetConnectMessageId(message.MessageId);
            return message;
        }, token).WaitAsync(token).ConfigureAwait(false);
    }

    /// <summary>
    /// Prints the server message, registers on success, and reconnects only when the server asks for it:
    /// immediately to a valid redirect URL, otherwise after the reconnect delay. Only a response to the CONNECT
    /// message sent on this connection is accepted.
    /// </summary>
    /// <returns>True when the current connection should be closed.</returns>
    private bool HandleConnectResponse(AgentConnection connection, AgentMessage message)
    {
        if (connection.IsRegistered)
        {
            _logger.LogDebug("Ignoring duplicate CONNECT response (ID: {Id})", message.MessageId);
            return false;
        }

        if (!connection.IsConnectResponse(message))
        {
            _logger.LogWarning("Ignoring CONNECT response with ID {Id}, which does not answer the CONNECT message sent on this connection",
                message.MessageId);
            return false;
        }

        ConnectResponse? response = message.GetPayloadAsJsonSafe<ConnectResponse>();
        if (response == null)
        {
            _logger.LogWarning("Received invalid CONNECT response from server: {Body}", message.GetPayloadAsString());
            return false;
        }

        if (response.Success)
        {
            _logger.LogInformation("Server: {Message}", response.Message);
            if (!connection.TryAcceptRegistration())
            {
                // The response timeout has just terminated the connection
                return true;
            }
            Volatile.Write(ref _connectFailures, 0);
            _logger.LogInformation("Agent registered with server");
            RaiseEvent(Registered, nameof(Registered));
            return false;
        }

        _logger.Log(response.ShouldReconnect ? NextConnectFailureLevel() : LogLevel.Warning, "Server: {Message}", response.Message);
        _reconnectImmediately = ApplyRedirect(response.RedirectUrl) && response.ShouldReconnect;

        if (!response.ShouldReconnect)
        {
            _logger.LogError("Server rejected CONNECT. The agent will not reconnect until the plugin is reloaded.");
            try
            {
                _lifetimeCts.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Client has been disposed, which already cancelled the token
            }
        }

        return true;
    }

    /// <summary>
    /// Switches the runtime endpoint to the redirect URL; an invalid or non-WebSocket URL keeps the current endpoint.
    /// </summary>
    /// <returns>True when the runtime endpoint was switched.</returns>
    private bool ApplyRedirect(string? redirectUrl)
    {
        if (string.IsNullOrEmpty(redirectUrl))
        {
            return false;
        }

        if (Uri.TryCreate(redirectUrl, UriKind.Absolute, out Uri? redirectUri) &&
            (string.Equals(redirectUri.Scheme, Uri.UriSchemeWs, StringComparison.Ordinal) ||
             string.Equals(redirectUri.Scheme, Uri.UriSchemeWss, StringComparison.Ordinal)))
        {
            _redirectUri = redirectUri;
            _logger.LogInformation("Server requested a redirect to {Uri}", redirectUri);
            return true;
        }

        _logger.LogWarning("Server supplied an invalid CONNECT redirect: {Url}", redirectUrl);
        return false;
    }

    /// <summary>
    /// Queues an agent-initiated message with a JSON payload on the current connection; it is numbered and
    /// serialized when it is sent. The message is dropped if the agent is not registered with the server yet.
    /// </summary>
    /// <returns>A task that completes once the message has been sent or dropped; it never fails.</returns>
    public Task SendAsync<T>(MessageType type, T payload, CancellationToken cancellationToken = default) =>
        _connection?.SendAsync(type, payload, cancellationToken) ?? Task.CompletedTask;

    /// <summary>
    /// Queues a message on the current connection. The message is dropped if the agent is not registered with the
    /// server yet. A response to a server request is sent with <see cref="IAgentConnection.Send"/> instead, so that it
    /// is never sent on a later connection than the request was received on.
    /// </summary>
    /// <returns>A task that completes once the message has been sent or dropped; it never fails.</returns>
    public Task SendAsync(AgentMessage message, CancellationToken cancellationToken = default) =>
        _connection?.SendAsync(message, cancellationToken) ?? Task.CompletedTask;

    /// <inheritdoc />
    public Task<AgentMessage> RequestAsync<T>(MessageType type, T payload, TimeSpan timeout,
        CancellationToken cancellationToken = default) =>
        RegisteredConnection?.RequestAsync(type, payload, timeout, cancellationToken) ??
        Task.FromException<AgentMessage>(
            new AgentNotConnectedException($"The {type} request was not sent: the agent is not connected"));

    /// <summary>
    /// Tells the server why the agent is about to disconnect, with a DISCONNECT message on the registered connection.
    /// Blocks the caller until the message has been sent, for at most <see cref="DisconnectTimeout"/>, as the process
    /// may exit right after, e.g. when the server shuts down. Does nothing if the agent is not registered.
    /// </summary>
    public void SendDisconnect(string? reason)
    {
        AgentConnection? connection = RegisteredConnection;
        if (connection == null)
        {
            return;
        }

        Task sent = connection.SendAsync(MessageType.Disconnect, new DisconnectPayload { Reason = reason },
            CancellationToken.None);
        if (!sent.Wait(DisconnectTimeout, CancellationToken.None))
        {
            _logger.LogWarning("The DISCONNECT message was not sent within {Timeout}", DisconnectTimeout);
        }
    }

    /// <summary>
    /// Fire-and-forget variant of <see cref="SendAsync{T}(MessageType, T, CancellationToken)"/>.
    /// Send failures are logged, not thrown.
    /// </summary>
    public void Send<T>(MessageType type, T payload)
    {
        _ = SendAsync(type, payload, CancellationToken.None);
    }

    /// <summary>
    /// Fire-and-forget variant of <see cref="SendAsync(AgentMessage, CancellationToken)"/>.
    /// Send failures are logged, not thrown.
    /// </summary>
    public void Send(AgentMessage message)
    {
        _ = SendAsync(message, CancellationToken.None);
    }

    /// <summary>
    /// Queues a message on the given connection for the sending task, so that callers, including the main game
    /// thread, never serialize messages or write to the socket themselves. Only CONNECT messages are sent before the
    /// connection is registered.
    /// </summary>
    internal Task Enqueue(AgentConnection connection, MessageType type, Func<AgentMessage> build,
        CancellationToken cancellationToken)
    {
        if (!CanSend(connection, type) || cancellationToken.IsCancellationRequested)
        {
            return Task.CompletedTask;
        }

        OutgoingMessage message = new(type, build, connection, cancellationToken);
        if (!_outgoing.Writer.TryWrite(message))
        {
            // The client has been disposed
            return Task.CompletedTask;
        }
        return message.Sent.Task;
    }

    private bool CanSend(AgentConnection connection, MessageType type) =>
        connection.IsActive && connection == _connection && connection.Socket.State == WebSocketState.Open &&
        (connection.IsRegistered || type == MessageType.Connect);

    /// <summary>
    /// Sends the queued messages one at a time, in order, until the client is disposed.
    /// </summary>
    private async Task SendLoopAsync()
    {
        await foreach (OutgoingMessage message in _outgoing.Reader.ReadAllAsync(CancellationToken.None).ConfigureAwait(false))
        {
            await SendQueuedAsync(message).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Sends a queued message, unless its connection has ended meanwhile. A message that cannot be serialized is
    /// dropped; a failed or stalled write terminates the connection, as the socket can no longer be trusted, so that
    /// the agent reconnects.
    /// </summary>
    private async Task SendQueuedAsync(OutgoingMessage queued)
    {
        AgentConnection connection = queued.Connection;
        AgentMessage? message = null;
        try
        {
            // A message queued for a lost or no longer registered connection is dropped, not sent on the next one
            if (!CanSend(connection, queued.Type) || queued.CancellationToken.IsCancellationRequested)
            {
                return;
            }

            try
            {
                message = queued.Build();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to serialize WebSocket message of type {Type}", queued.Type);
                return;
            }

            using CancellationTokenSource sendCts = CancellationTokenSource.CreateLinkedTokenSource(connection.Token);
            sendCts.CancelAfter(SendTimeout);
            byte[] bytes = message.ToBytes();
            await connection.Socket.SendAsync(bytes, WebSocketMessageType.Binary, true, sendCts.Token)
                .ConfigureAwait(false);
            _logger.LogDebug("Sent message ID: {MessageId}, Type: {Type} ({TypeCode}), Payload size: {Length} bytes",
                message.MessageId, message.Type, message.TypeCode, message.Payload.Length);
        }
        catch (Exception ex)
        {
            if (connection.IsActive)
            {
                _logger.LogExpectedFailure(LogLevel.Warning, ex, "Failed to send message ID {Id}, Type {Type}; closing the connection",
                    message?.MessageId, queued.Type);
                connection.Terminate();
            }
        }
        finally
        {
            queued.Sent.TrySetResult();
        }
    }

    private async Task ReceiveLoopAsync(AgentConnection connection)
    {
        ClientWebSocket ws = connection.Socket;
        CancellationToken token = connection.Token;
        byte[] buffer = new byte[8192];
        using MemoryStream ms = new MemoryStream();

        while (ws.State == WebSocketState.Open && !token.IsCancellationRequested)
        {
            ms.SetLength(0);
            if (!await ReceiveMessageAsync(connection, buffer, ms).ConfigureAwait(false))
            {
                return;
            }

            if (ms.Length < AgentMessage.HeaderSize)
            {
                _logger.LogWarning("Received message shorter than header size ({Length} < {HeaderSize})", ms.Length, AgentMessage.HeaderSize);
                continue;
            }

            try
            {
                AgentMessage agentMessage = AgentMessage.FromBytes(ms.GetBuffer().AsSpan(0, (int)ms.Length));

                if (agentMessage.Type == MessageType.Connect)
                {
                    if (HandleConnectResponse(connection, agentMessage))
                    {
                        return;
                    }
                }
                else if (!connection.IsRegistered)
                {
                    _logger.LogWarning("Ignoring message ID {Id}, Type {Type} ({TypeCode}) received before the agent was registered",
                        agentMessage.MessageId, agentMessage.Type, agentMessage.TypeCode);
                }
                else if (agentMessage.MessageId > 0)
                {
                    // The agent numbers its messages with positive IDs and the server with negative ones, so this
                    // answers a request of the agent
                    _logger.LogDebug("Received response ID: {MessageId}, Type: {Type} ({TypeCode}), Payload size: {Length} bytes",
                        agentMessage.MessageId, agentMessage.Type, agentMessage.TypeCode, agentMessage.Payload.Length);
                    if (!connection.TryCompleteRequest(agentMessage))
                    {
                        _logger.LogWarning("Ignoring response ID {Id}, Type {Type} ({TypeCode}), which answers no pending request; it may have timed out",
                            agentMessage.MessageId, agentMessage.Type, agentMessage.TypeCode);
                    }
                }
                else
                {
                    _messageHandler?.Invoke(connection, agentMessage);
                }
            }
            catch (Exception ex) when (!token.IsCancellationRequested)
            {
                _logger.LogError(ex, "Error deserializing or processing received WebSocket message");
            }
        }
    }

    /// <summary>
    /// Reads the frames of the next message into the stream. A close frame, a non-binary message, or a message larger
    /// than <see cref="MaxIncomingMessageSize"/> closes the connection.
    /// </summary>
    /// <returns>False when the connection has been closed.</returns>
    private async Task<bool> ReceiveMessageAsync(AgentConnection connection, byte[] buffer, MemoryStream ms)
    {
        CancellationToken token = connection.Token;
        WebSocketReceiveResult result;
        do
        {
            result = await connection.Socket.ReceiveAsync(new ArraySegment<byte>(buffer), token).ConfigureAwait(false);

            if (result.MessageType == WebSocketMessageType.Close)
            {
                _logger.Log(connection.IsRegistered ? LogLevel.Warning : NextConnectFailureLevel(),
                    "The agent server closed the connection: {Status} {StatusDescription}", result.CloseStatus, result.CloseStatusDescription);
                await CloseAsync(connection, WebSocketCloseStatus.NormalClosure, "Closing").ConfigureAwait(false);
                return false;
            }

            if (result.MessageType != WebSocketMessageType.Binary)
            {
                _logger.LogWarning("Received unsupported {MessageType} WebSocket message; closing the connection",
                    result.MessageType);
                await CloseAsync(connection, WebSocketCloseStatus.InvalidMessageType, "Only binary messages are supported")
                    .ConfigureAwait(false);
                return false;
            }

            if (ms.Length + result.Count > MaxIncomingMessageSize)
            {
                _logger.LogWarning("Received message larger than {MaxSize} bytes; closing the connection", MaxIncomingMessageSize);
                await CloseAsync(connection, WebSocketCloseStatus.MessageTooBig, "Message too big").ConfigureAwait(false);
                return false;
            }

            await ms.WriteAsync(buffer.AsMemory(0, result.Count), token).ConfigureAwait(false);
        } while (!result.EndOfMessage);

        return true;
    }

    /// <summary>
    /// Sends a close frame without waiting for the server's; the socket is aborted once the receiving loop returns.
    /// </summary>
    private async Task CloseAsync(AgentConnection connection, WebSocketCloseStatus status, string description)
    {
        try
        {
            using CancellationTokenSource closeCts = CancellationTokenSource.CreateLinkedTokenSource(connection.Token);
            closeCts.CancelAfter(CloseTimeout);
            await connection.Socket.CloseOutputAsync(status, description, closeCts.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or InvalidOperationException
                                       or ObjectDisposedException)
        {
            _logger.LogDebug(ex, "Failed to close the WebSocket connection gracefully");
        }
    }

    /// <summary>
    /// Counts a failed attempt to connect and register, and picks the level to log it at: a warning for the first
    /// failure since the agent was last registered, and then at most every <see cref="ConnectFailureWarningInterval"/>,
    /// so that an unreachable server does not flood the console; debug otherwise.
    /// </summary>
    private LogLevel NextConnectFailureLevel()
    {
        long now = Environment.TickCount64;
        bool isFirst = Interlocked.Increment(ref _connectFailures) == 1;
        long lastWarningAt = Interlocked.Read(ref _lastConnectFailureWarningAt);
        if (!isFirst && now - lastWarningAt < (long)ConnectFailureWarningInterval.TotalMilliseconds)
        {
            return LogLevel.Debug;
        }

        Interlocked.Exchange(ref _lastConnectFailureWarningAt, now);
        return LogLevel.Warning;
    }

    /// <summary>
    /// Whether the exception is a network failure, such as an unreachable server or a dropped connection, which is
    /// expected from time to time and logged without its stack trace.
    /// </summary>
    private static bool IsConnectionFailure(Exception ex) =>
        ex is WebSocketException or IOException or HttpRequestException or SocketException or TimeoutException
            or OperationCanceledException;

    private void RaiseEvent(EventHandler? handler, string eventName)
    {
        try
        {
            handler?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unhandled exception in {Event} event handler", eventName);
        }
    }

    private static void ScheduleTimer(Timer timer, TimeSpan dueTime)
    {
        try
        {
            timer.Change(dueTime, Timeout.InfiniteTimeSpan);
        }
        catch (ObjectDisposedException)
        {
            // Client has been disposed
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _isDisposed, 1) == 1)
        {
            return;
        }

        // Ends the sending task once it has dropped the messages still queued
        _outgoing.Writer.TryComplete();
        // Also cancels the current connection, whose token is linked to the lifetime token
        _lifetimeCts.Cancel();

        // Synchronous dispose stops timers immediately without waiting for in-flight callbacks,
        // avoiding blocking the main game thread during plugin unload.
        _connectTimer.Dispose();

        // The connecting task disposes the connection once its receiving loop has returned
        _connection?.Terminate();

        // Safe after Cancel(): background operations only observe the cached, already cancelled _lifetimeToken.
        _lifetimeCts.Dispose();
    }

    /// <summary>
    /// A queued message. Agent-initiated messages are built, which numbers and serializes them, only when sent,
    /// so that neither happens on the queuing thread and message IDs follow the sending order.
    /// </summary>
    private sealed class OutgoingMessage(MessageType type, Func<AgentMessage> build, AgentConnection connection,
        CancellationToken cancellationToken)
    {
        public MessageType Type { get; } = type;
        public Func<AgentMessage> Build { get; } = build;
        public AgentConnection Connection { get; } = connection;
        public CancellationToken CancellationToken { get; } = cancellationToken;
        public TaskCompletionSource Sent { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
