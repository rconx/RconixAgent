using System;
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
/// sending/receiving binary protocol messages, and automatic reconnection.
/// </summary>
public sealed class AgentWebSocketClient : IAsyncDisposable, IDisposable
{
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(15);

    private readonly AgentConfig _config;
    private readonly ConnectPayload _connectPayload;
    private readonly MessageDispatcher _dispatcher;
    private readonly ILogger _logger;

    private readonly CancellationTokenSource _lifetimeCts = new();
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private readonly Timer _connectTimer;
    private readonly Timer _connectRetryTimer;

    private ClientWebSocket? _webSocket;
    private int _messageIdCounter;
    private int _isStarted;
    private int _isDisposed;
    private volatile bool _isRegistered;

    /// <summary>
    /// True once the server has accepted the CONNECT message on the current connection.
    /// </summary>
    public bool IsRegistered => _isRegistered;

    public AgentWebSocketClient(
        AgentConfig config,
        ConnectPayload connectPayload,
        MessageDispatcher dispatcher,
        ILogger logger)
    {
        _config = config;
        _connectPayload = connectPayload;
        _dispatcher = dispatcher;
        _logger = logger;

        _connectTimer = new Timer(_ => _ = ConnectAsync(), null, Timeout.Infinite, Timeout.Infinite);
        _connectRetryTimer = new Timer(_ => _ = SendConnectMessageAsync(), null, Timeout.Infinite, Timeout.Infinite);
    }

    /// <summary>
    /// Starts connecting to the agent server in the background.
    /// </summary>
    public void Start()
    {
        if (Interlocked.Exchange(ref _isStarted, 1) == 1) return;
        ScheduleTimer(_connectTimer, TimeSpan.Zero);
    }

    /// <summary>
    /// Sends an agent-initiated message with a JSON payload and a newly generated message ID.
    /// The message is dropped if the agent is not registered with the server yet.
    /// </summary>
    public ValueTask SendMessageAsync<T>(MessageType type, T payload, CancellationToken cancellationToken = default)
    {
        if (!_isRegistered)
        {
            return ValueTask.CompletedTask;
        }

        return SendAsync(AgentMessage.CreateJson(NextMessageId(), type, payload), cancellationToken);
    }

    /// <summary>
    /// Generates next unique positive message ID for client-initiated messages.
    /// </summary>
    private short NextMessageId()
    {
        // Cycle through 1..short.MaxValue; negative IDs are reserved for server-initiated messages
        uint next = (uint)Interlocked.Increment(ref _messageIdCounter);
        return (short)((next - 1) % short.MaxValue + 1);
    }

    /// <summary>
    /// Opens a new WebSocket connection, sends CONNECT and processes incoming messages until disconnected,
    /// then schedules a reconnect.
    /// </summary>
    private async Task ConnectAsync()
    {
        var token = _lifetimeCts.Token;
        if (token.IsCancellationRequested) return;

        var uri = new Uri(_config.ServerUrl);
        var ws = new ClientWebSocket();

        try
        {
            _logger.LogInformation("Connecting to agent server: {Uri}", uri);

            using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(token);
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
            _logger.LogWarning("WebSocket error or disconnection: {Message}", ex.Message);
        }
        finally
        {
            _isRegistered = false;
            _webSocket = null;
            ScheduleTimer(_connectRetryTimer, Timeout.InfiniteTimeSpan);
            ws.Abort();
            ws.Dispose();
        }

        if (!token.IsCancellationRequested)
        {
            int reconnectDelaySec = Math.Max(1, _config.ReconnectDelaySeconds);
            _logger.LogInformation("Reconnecting in {Seconds}s...", reconnectDelaySec);
            ScheduleTimer(_connectTimer, TimeSpan.FromSeconds(reconnectDelaySec));
        }
    }

    /// <summary>
    /// Sends the CONNECT message and schedules a resend in case the server does not respond in time.
    /// </summary>
    private async Task SendConnectMessageAsync()
    {
        var token = _lifetimeCts.Token;
        if (_isRegistered || _webSocket == null || token.IsCancellationRequested) return;

        try
        {
            _logger.LogInformation("Sending CONNECTION message to server...");
            await SendAsync(AgentMessage.CreateJson(NextMessageId(), MessageType.Connect, _connectPayload), token).ConfigureAwait(false);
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
    /// Handles the server's response to CONNECT: registers the agent on success, stops the client on rejection.
    /// </summary>
    private void HandleConnectResponse(AgentMessage message)
    {
        if (_isRegistered)
        {
            _logger.LogDebug("Ignoring duplicate CONNECT response (ID: {Id})", message.MessageId);
            return;
        }

        ConnectResponse? response = null;
        try
        {
            response = message.GetPayloadAsJson<ConnectResponse>();
        }
        catch (JsonException)
        {
            // Handled below
        }

        if (response == null)
        {
            _logger.LogWarning("Received invalid CONNECT response from server: {Body}", message.GetPayloadAsString());
            return;
        }

        if (response.Success)
        {
            _isRegistered = true;
            ScheduleTimer(_connectRetryTimer, Timeout.InfiniteTimeSpan);
            _logger.LogInformation("Agent registered with server");
        }
        else
        {
            _logger.LogError("Server rejected CONNECT: {Error}. The agent will not reconnect until the plugin is reloaded.", response.Error);
            _lifetimeCts.Cancel();
        }
    }

    /// <summary>
    /// Thread-safe send of an AgentMessage over the current WebSocket connection.
    /// </summary>
    private async ValueTask SendAsync(AgentMessage message, CancellationToken cancellationToken)
    {
        var ws = _webSocket;
        if (ws == null || ws.State != WebSocketState.Open)
        {
            return;
        }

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

    private async Task ReceiveLoopAsync(ClientWebSocket ws, CancellationToken stoppingToken)
    {
        byte[] buffer = new byte[8192];
        using var ms = new MemoryStream();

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

                ms.Write(buffer, 0, result.Count);

            } while (!result.EndOfMessage);

            if (ms.Length < AgentMessage.HeaderSize)
            {
                _logger.LogWarning("Received message shorter than header size ({Length} < {HeaderSize})", ms.Length, AgentMessage.HeaderSize);
                continue;
            }

            try
            {
                var agentMessage = AgentMessage.FromBytes(ms.ToArray());

                if (agentMessage.Type == MessageType.Connect)
                {
                    HandleConnectResponse(agentMessage);
                    continue;
                }

                var responseMessage = await _dispatcher.DispatchAsync(agentMessage).ConfigureAwait(false);
                if (responseMessage != null)
                {
                    await SendAsync(responseMessage, stoppingToken).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                _logger.LogError(ex, "Error deserializing or processing received WebSocket message");
            }
        }
    }

    private void ScheduleTimer(Timer timer, TimeSpan dueTime)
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

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _isDisposed, 1) == 1) return;

        _lifetimeCts.Cancel();

        await _connectTimer.DisposeAsync().ConfigureAwait(false);
        await _connectRetryTimer.DisposeAsync().ConfigureAwait(false);

        try
        {
            _webSocket?.Abort();
        }
        catch
        {
            // Ignore
        }

        // _lifetimeCts and _sendLock are intentionally not disposed: in-flight background operations
        // may still observe them while unwinding after cancellation.
    }

    public void Dispose()
    {
        try
        {
            DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Error while stopping WebSocket client during unload");
        }
    }
}
