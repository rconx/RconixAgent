using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net.WebSockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using RconixAgent.Config;
using RconixAgent.Handlers;
using RconixAgent.Protocol;
using RconixAgent.Protocol.Models;

namespace RconixAgent.Services;

/// <summary>
/// Manages the WebSocket connection lifecycle: connecting, registering the agent with a CONNECT message,
/// sending/receiving binary protocol messages, confirming delivery with OK messages, and automatic reconnection.
/// </summary>
public sealed class AgentWebSocketClient : IDisposable
{
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(15);

    /// <summary>
    /// How many times an unconfirmed message is re-sent; the wait for OK doubles after every attempt.
    /// </summary>
    internal const int MaxRetries = 5;
    internal static readonly TimeSpan FirstOkTimeout = TimeSpan.FromSeconds(1);

    private readonly AgentConfig _config;
    private readonly Func<CancellationToken, Task<ConnectPayload>> _connectPayloadProvider;
    private readonly ILogger _logger;

    private readonly CancellationTokenSource _lifetimeCts = new();
    // Cached so background operations can still observe cancellation after _lifetimeCts is disposed
    private readonly CancellationToken _lifetimeToken;
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private readonly Timer _connectTimer;
    private readonly Timer _connectRetryTimer;
    private readonly ConcurrentDictionary<short, PendingMessage> _pendingMessages = new();
    private readonly ReceivedMessageIds _receivedMessageIds = new();

    private ClientWebSocket? _webSocket;
    // Runtime endpoint only; keep the user's configured bootstrap URL unchanged.
    private Uri? _redirectUri;
    private MessageDispatcher? _dispatcher;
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
        StatsCollector statsCollector,
        ILogger logger)
        : this(config, statsCollector.GetConnectPayload, logger)
    {
    }

    internal AgentWebSocketClient(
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
    }

    /// <summary>
    /// Starts connecting to the agent server in the background with the given dispatcher.
    /// </summary>
    public void Start(MessageDispatcher dispatcher)
    {
        _dispatcher = dispatcher;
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
        bool reconnectImmediately = false;

        try
        {
            _logger.LogInformation("Connecting to agent server: {Uri}", uri);

            using CancellationTokenSource connectCts = CancellationTokenSource.CreateLinkedTokenSource(token);
            connectCts.CancelAfter(ConnectTimeout);
            await ws.ConnectAsync(uri, connectCts.Token).ConfigureAwait(false);

            _logger.LogInformation("WebSocket connected successfully to {Uri}", uri);
            _webSocket = ws;
            _receivedMessageIds.Clear();

            await SendConnectMessageAsync().ConfigureAwait(false);
            reconnectImmediately = await ReceiveLoopAsync(ws, token).ConfigureAwait(false);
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
            DropPendingMessages();
            ws.Abort();
            ws.Dispose();

            if (wasRegistered)
            {
                RaiseEvent(Disconnected, nameof(Disconnected));
            }
        }

        if (!token.IsCancellationRequested)
        {
            int reconnectDelaySec = reconnectImmediately ? 0 : Math.Max(1, _config.ReconnectDelaySeconds);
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
            await SendAsync(AgentMessage.CreateJson(NextMessageId(), MessageType.Connect, payload), token).ConfigureAwait(false);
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
    /// Registers on success, follows valid regional redirects, and stops only on authentication rejection.
    /// </summary>
    /// <returns>True when the current connection should be replaced immediately by a regional connection.</returns>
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
            _isRegistered = true;
            ScheduleTimer(_connectRetryTimer, Timeout.InfiniteTimeSpan);
            _logger.LogInformation("Agent registered with server");
            RaiseEvent(Registered, nameof(Registered));
        }
        else if (response.ErrorType is ConnectErrorType.Redirect)
        {
            if (Uri.TryCreate(response.RedirectUrl, UriKind.Absolute, out Uri? redirectUri))
            {
                _redirectUri = redirectUri;
                _logger.LogInformation("Server requested a regional redirect to {Uri}", redirectUri);
                ScheduleTimer(_connectRetryTimer, Timeout.InfiniteTimeSpan);
                // Return through ConnectAsync's cleanup before reconnecting without a delay.
                return true;
            }

            _logger.LogWarning("Server supplied an invalid CONNECT redirect; retrying the current endpoint");
            ScheduleTimer(_connectRetryTimer, Timeout.InfiniteTimeSpan);
            _webSocket?.Abort();
        }
        else if (response.ErrorType is ConnectErrorType.InvalidToken or ConnectErrorType.AlreadyAuthenticated)
        {
            _logger.LogError("Server rejected CONNECT: {Error}. The agent will not reconnect until the plugin is reloaded.", response.Error);
            try
            {
                _lifetimeCts.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Client has been disposed, which already cancelled the token
            }
        }
        else
        {
            RetryAfterConnectFailure(response);
        }

        return false;
    }

    /// <summary>
    /// Generic and unknown backend errors must not disable the agent.
    /// </summary>
    private void RetryAfterConnectFailure(ConnectResponse response)
    {
        if (response.ErrorType is not (null or ConnectErrorType.Generic))
        {
            _logger.LogWarning("Unknown CONNECT error type: {ErrorType} (the error type is unknown, you might want to update the agent)", response.ErrorType);
        }

        _logger.LogWarning("CONNECT failed: {Error}. Retrying after reconnect.", response.Error);
        ScheduleTimer(_connectRetryTimer, Timeout.InfiniteTimeSpan);
        _webSocket?.Abort();
    }

    /// <summary>
    /// Sends an agent-initiated message with a JSON payload and a newly generated message ID.
    /// The message is dropped if the agent is not registered with the server yet.
    /// </summary>
    public ValueTask SendAsync<T>(MessageType type, T payload, CancellationToken cancellationToken = default)
    {
        if (!_isRegistered)
        {
            return ValueTask.CompletedTask;
        }

        return SendAsync(AgentMessage.CreateJson(NextMessageId(), type, payload), cancellationToken);
    }

    /// <summary>
    /// Thread-safe send of an AgentMessage over the current WebSocket connection.
    /// A message that requires OK is re-sent until the server confirms it or the retries run out.
    /// </summary>
    public async ValueTask SendAsync(AgentMessage message, CancellationToken cancellationToken = default)
    {
        if (!_isRegistered && message.Type != MessageType.Connect)
        {
            return;
        }

        ClientWebSocket? ws = _webSocket;
        if (ws == null || ws.State != WebSocketState.Open)
        {
            return;
        }

        if (message.RequiresOk)
        {
            Track(ws, message);
        }

        await WriteAsync(ws, message, cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask WriteAsync(ClientWebSocket ws, AgentMessage message, CancellationToken cancellationToken)
    {
        byte[] bytes = message.ToBytes();

        await _sendLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (ws.State == WebSocketState.Open)
            {
                await ws.SendAsync(
                    new ArraySegment<byte>(bytes),
                    WebSocketMessageType.Binary,
                    true,
                    cancellationToken
                ).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to send WebSocket message ID {Id}, Type {Type}", message.MessageId, message.Type);
        }
        finally
        {
            _sendLock.Release();
        }
    }

    private void Track(ClientWebSocket ws, AgentMessage message)
    {
        PendingMessage pending = new PendingMessage(ws, message, state => _ = ResendAsync((PendingMessage)state!));
        Acknowledge(message.MessageId);
        _pendingMessages[message.MessageId] = pending;
        ScheduleTimer(pending.Timer, OkTimeout(0));
    }

    private async Task ResendAsync(PendingMessage pending)
    {
        AgentMessage message = pending.Message;
        if (!_pendingMessages.TryGetValue(message.MessageId, out PendingMessage? current) || current != pending)
        {
            return;
        }

        if (pending.Retries >= MaxRetries)
        {
            _logger.LogWarning("Server did not confirm message ID {Id}, Type {Type} after {Retries} retries",
                message.MessageId, message.Type, pending.Retries);
            if (_pendingMessages.TryRemove(new KeyValuePair<short, PendingMessage>(message.MessageId, pending)))
            {
                pending.Dispose();
            }
            return;
        }

        pending.Retries++;
        _logger.LogDebug("Re-sending message ID {Id}, Type {Type} (retry {Retry})", message.MessageId, message.Type, pending.Retries);
        ScheduleTimer(pending.Timer, OkTimeout(pending.Retries));
        await WriteAsync(pending.Socket, message, _lifetimeToken).ConfigureAwait(false);
    }

    internal static TimeSpan OkTimeout(int retries) => TimeSpan.FromTicks(FirstOkTimeout.Ticks << retries);

    private void Acknowledge(short messageId)
    {
        if (_pendingMessages.TryRemove(messageId, out PendingMessage? pending))
        {
            pending.Dispose();
        }
    }

    private void DropPendingMessages()
    {
        foreach (short messageId in _pendingMessages.Keys)
        {
            Acknowledge(messageId);
        }
    }

    /// <summary>
    /// Fire-and-forget variant of <see cref="SendAsync{T}(MessageType, T, CancellationToken)"/>.
    /// Send failures are logged, not thrown.
    /// </summary>
    public void Send<T>(MessageType type, T payload)
    {
        _ = SendAsync(type, payload, _lifetimeToken).AsTask();
    }

    /// <summary>
    /// Fire-and-forget variant of <see cref="SendAsync(AgentMessage, CancellationToken)"/>.
    /// Send failures are logged, not thrown.
    /// </summary>
    public void Send(AgentMessage message)
    {
        _ = SendAsync(message, _lifetimeToken).AsTask();
    }

    private async Task<bool> ReceiveLoopAsync(ClientWebSocket ws, CancellationToken stoppingToken)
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
                    return false;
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
                AgentMessage agentMessage;
                if (ms.TryGetBuffer(out ArraySegment<byte> segment))
                {
                    agentMessage = AgentMessage.FromBytes(segment.AsSpan(0, (int)ms.Length));
                }
                else
                {
                    agentMessage = AgentMessage.FromBytes(ms.ToArray());
                }

                if (await HandleReceivedMessageAsync(agentMessage, stoppingToken).ConfigureAwait(false))
                {
                    return true;
                }
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                _logger.LogError(ex, "Error deserializing or processing received WebSocket message");
            }
        }

        return false;
    }

    /// <summary>
    /// Confirms every message that requires OK, including re-sent ones, but dispatches each message only once.
    /// </summary>
    /// <returns>True when the current connection should be replaced immediately by a regional connection.</returns>
    private async Task<bool> HandleReceivedMessageAsync(AgentMessage message, CancellationToken stoppingToken)
    {
        if (message.Type == MessageType.Ok)
        {
            Acknowledge(message.MessageId);
            return false;
        }

        if (message.Type == MessageType.Connect)
        {
            return HandleConnectResponse(message);
        }

        await SendAsync(new AgentMessage(message.MessageId, MessageType.Ok), stoppingToken).ConfigureAwait(false);
        if (_receivedMessageIds.Add(message.MessageId))
        {
            _dispatcher?.Dispatch(message);
        }
        else
        {
            _logger.LogDebug("Ignoring re-sent message ID {Id}, Type {Type}", message.MessageId, message.Type);
        }

        return false;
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

        _lifetimeCts.Cancel();

        // Synchronous dispose stops timers immediately without waiting for in-flight callbacks,
        // avoiding blocking the main game thread during plugin unload.
        _connectTimer.Dispose();
        _connectRetryTimer.Dispose();
        DropPendingMessages();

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

        // _sendLock is intentionally not disposed: in-flight sends may still release it while unwinding.
    }

    private sealed class PendingMessage : IDisposable
    {
        public PendingMessage(ClientWebSocket socket, AgentMessage message, TimerCallback resend)
        {
            Socket = socket;
            Message = message;
            Timer = new Timer(resend, this, Timeout.Infinite, Timeout.Infinite);
        }

        public ClientWebSocket Socket { get; }
        public AgentMessage Message { get; }
        public Timer Timer { get; }
        public int Retries { get; set; }

        public void Dispose() => Timer.Dispose();
    }
}
