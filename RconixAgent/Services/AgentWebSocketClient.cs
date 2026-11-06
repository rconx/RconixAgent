using System;
using System.IO;
using System.Net.WebSockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using RconixAgent.Config;
using RconixAgent.Protocol;
using RconixAgent.Protocol.Models;

namespace RconixAgent.Services;

/// <summary>
/// Manages the WebSocket connection lifecycle: connecting, registering the agent with a CONNECT message,
/// sending/receiving binary protocol messages, and automatic reconnection. All socket work runs on background
/// threads: received messages are handled on the receiving thread, and sends only queue the message for a single
/// sending task, so they never block the caller, such as the main game thread.
/// </summary>
public sealed class AgentWebSocketClient : IDisposable
{
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(15);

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
    private readonly Timer _connectRetryTimer;

    private ClientWebSocket? _webSocket;
    // Runtime endpoint only; keep the user's configured bootstrap URL unchanged.
    private Uri? _redirectUri;
    // Set when the server redirects this connection, so the next connection skips the reconnect delay.
    private bool _reconnectImmediately;
    private Action<AgentMessage>? _messageHandler;
    private int _messageIdCounter;
    private int _isStarted;
    private int _isDisposed;
    private volatile bool _isRegistered;

    /// <summary>
    /// True once the server has accepted the CONNECT message on the current connection.
    /// </summary>
    public bool IsRegistered => _isRegistered;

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
        _connectRetryTimer = new Timer(state => _ = SendConnectMessageAsync(), null, Timeout.Infinite, Timeout.Infinite);
        // Not tied to the lifetime token: the loop ends once Dispose completes the queue
        _ = Task.Run(SendLoopAsync, CancellationToken.None);
    }

    /// <summary>
    /// Starts connecting to the agent server in the background; server messages other than CONNECT responses
    /// are passed to the given handler on the receiving thread.
    /// </summary>
    public void Start(Action<AgentMessage> messageHandler)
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
    private short NextMessageId()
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
    /// Opens a new WebSocket connection, sends CONNECT and processes incoming messages until disconnected,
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
        ClientWebSocket ws = new ClientWebSocket();

        try
        {
            _logger.LogInformation("Connecting to agent server: {Uri}", uri);

            using CancellationTokenSource connectCts = CancellationTokenSource.CreateLinkedTokenSource(token);
            connectCts.CancelAfter(ConnectTimeout);
            await ws.ConnectAsync(uri, connectCts.Token).ConfigureAwait(false);

            _logger.LogInformation("WebSocket connected successfully to {Uri}", uri);
            _webSocket = ws;

            await SendConnectMessageAsync().ConfigureAwait(false);
            await ReceiveLoopAsync(ws, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Client is stopping
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "WebSocket error or disconnection");
        }
        finally
        {
            bool wasRegistered = _isRegistered;
            _isRegistered = false;
            _webSocket = null;
            ScheduleTimer(_connectRetryTimer, Timeout.InfiniteTimeSpan);
            ws.Abort();
            ws.Dispose();

            if (wasRegistered)
            {
                RaiseEvent(Disconnected, nameof(Disconnected));
            }
        }

        if (!token.IsCancellationRequested)
        {
            int reconnectDelaySec = _reconnectImmediately ? 0 : Math.Max(1, _config.ReconnectDelaySeconds);
            _reconnectImmediately = false;
            _logger.LogInformation("Reconnecting in {Seconds}s...", reconnectDelaySec);
            ScheduleTimer(_connectTimer, TimeSpan.FromSeconds(reconnectDelaySec));
        }
    }

    /// <summary>
    /// Sends the CONNECT message and schedules a resend in case the server does not respond in time.
    /// </summary>
    private async Task SendConnectMessageAsync()
    {
        CancellationToken token = _lifetimeToken;
        if (_isRegistered || _webSocket == null || token.IsCancellationRequested)
        {
            return;
        }

        try
        {
            // Gathered on every send so that reconnects and retries report the current server state
            ConnectPayload payload = await _connectPayloadProvider(token).ConfigureAwait(false);

            _logger.LogInformation("Sending CONNECTION message to server...");
            await SendAsync(MessageType.Connect, payload, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to send CONNECTION message");
        }

        if (!_isRegistered)
        {
            int timeoutSec = Math.Max(1, _config.ConnectResponseTimeoutSeconds);
            ScheduleTimer(_connectRetryTimer, TimeSpan.FromSeconds(timeoutSec));
        }
    }

    /// <summary>
    /// Prints the server message, registers on success, and reconnects only when the server asks for it:
    /// immediately to a valid redirect URL, otherwise after the reconnect delay.
    /// </summary>
    /// <returns>True when the current connection should be closed.</returns>
    private bool HandleConnectResponse(AgentMessage message)
    {
        if (_isRegistered)
        {
            _logger.LogDebug("Ignoring duplicate CONNECT response (ID: {Id})", message.MessageId);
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
            _isRegistered = true;
            ScheduleTimer(_connectRetryTimer, Timeout.InfiniteTimeSpan);
            _logger.LogInformation("Agent registered with server");
            RaiseEvent(Registered, nameof(Registered));
            return false;
        }

        _logger.LogWarning("Server: {Message}", response.Message);
        ScheduleTimer(_connectRetryTimer, Timeout.InfiniteTimeSpan);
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
    /// Queues an agent-initiated message with a JSON payload; it is numbered and serialized when it is sent.
    /// The message is dropped if the agent is not registered with the server yet.
    /// </summary>
    /// <returns>A task that completes once the message has been sent or dropped; it never fails.</returns>
    public Task SendAsync<T>(MessageType type, T payload, CancellationToken cancellationToken = default) =>
        Enqueue(type, () => AgentMessage.CreateJson(NextMessageId(), type, payload), cancellationToken);

    /// <summary>
    /// Queues a message, such as a response that keeps the message ID of its request.
    /// The message is dropped if the agent is not registered with the server yet, unless it is a CONNECT message.
    /// </summary>
    /// <returns>A task that completes once the message has been sent or dropped; it never fails.</returns>
    public Task SendAsync(AgentMessage message, CancellationToken cancellationToken = default) =>
        Enqueue(message.Type, () => message, cancellationToken);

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
    /// Queues a message for the sending task, so that callers, including the main game thread, never serialize
    /// messages or write to the socket themselves.
    /// </summary>
    private Task Enqueue(MessageType type, Func<AgentMessage> build, CancellationToken cancellationToken)
    {
        ClientWebSocket? ws = _webSocket;
        if ((!_isRegistered && type != MessageType.Connect) || ws == null || ws.State != WebSocketState.Open)
        {
            return Task.CompletedTask;
        }

        OutgoingMessage message = new(type, build, ws, cancellationToken);
        if (!_outgoing.Writer.TryWrite(message))
        {
            // The client has been disposed
            return Task.CompletedTask;
        }
        return message.Sent.Task;
    }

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

    private async Task SendQueuedAsync(OutgoingMessage queued)
    {
        AgentMessage? message = null;
        try
        {
            // A message queued for a lost or no longer registered connection is dropped, not sent on the next one
            ClientWebSocket ws = queued.Socket;
            if (ws != _webSocket || ws.State != WebSocketState.Open ||
                (!_isRegistered && queued.Type != MessageType.Connect) ||
                queued.CancellationToken.IsCancellationRequested || _lifetimeToken.IsCancellationRequested)
            {
                return;
            }

            message = queued.Build();
            await ws.SendAsync(message.ToBytes(), WebSocketMessageType.Binary, true, _lifetimeToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to send WebSocket message ID {Id}, Type {Type}", message?.MessageId, queued.Type);
        }
        finally
        {
            queued.Sent.TrySetResult();
        }
    }

    private async Task ReceiveLoopAsync(ClientWebSocket ws, CancellationToken stoppingToken)
    {
        byte[] buffer = new byte[8192];
        using MemoryStream ms = new MemoryStream();

        while (ws.State == WebSocketState.Open && !stoppingToken.IsCancellationRequested)
        {
            ms.SetLength(0);
            WebSocketReceiveResult result;

            do
            {
                result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), stoppingToken).ConfigureAwait(false);

                if (result.MessageType == WebSocketMessageType.Close)
                {
                    _logger.LogInformation("Server initiated WebSocket close: {StatusDescription}", result.CloseStatusDescription);
                    await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "Closing", stoppingToken).ConfigureAwait(false);
                    return;
                }

                await ms.WriteAsync(buffer.AsMemory(0, result.Count), stoppingToken).ConfigureAwait(false);
            } while (!result.EndOfMessage);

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
                    if (HandleConnectResponse(agentMessage))
                    {
                        return;
                    }
                }
                else
                {
                    _messageHandler?.Invoke(agentMessage);
                }
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                _logger.LogError(ex, "Error deserializing or processing received WebSocket message");
            }
        }
    }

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
        _lifetimeCts.Cancel();

        // Synchronous dispose stops timers immediately without waiting for in-flight callbacks,
        // avoiding blocking the main game thread during plugin unload.
        _connectTimer.Dispose();
        _connectRetryTimer.Dispose();

        try
        {
            _webSocket?.Abort();
            _webSocket?.Dispose();
        }
        catch
        {
            // Ignore
        }

        // Safe after Cancel(): background operations only observe the cached, already cancelled _lifetimeToken.
        _lifetimeCts.Dispose();
    }

    /// <summary>
    /// A queued message. Agent-initiated messages are built, which numbers and serializes them, only when sent,
    /// so that neither happens on the queuing thread and message IDs follow the sending order.
    /// </summary>
    private sealed class OutgoingMessage(MessageType type, Func<AgentMessage> build, ClientWebSocket socket,
        CancellationToken cancellationToken)
    {
        public MessageType Type { get; } = type;
        public Func<AgentMessage> Build { get; } = build;
        public ClientWebSocket Socket { get; } = socket;
        public CancellationToken CancellationToken { get; } = cancellationToken;
        public TaskCompletionSource Sent { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
