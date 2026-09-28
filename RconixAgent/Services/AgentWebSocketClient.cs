using System;
using System.IO;
using System.Net.WebSockets;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using CounterStrikeSharp.API.Core;
using Microsoft.Extensions.Logging;
using RconixAgent.Config;
using RconixAgent.Handlers;
using RconixAgent.Protocol;

namespace RconixAgent.Services;

/// <summary>
/// Manages the WebSocket connection lifecycle, sending/receiving binary protocol messages,
/// and automatic reconnection.
/// </summary>
public sealed class AgentWebSocketClient : IAsyncDisposable
{
    private readonly AgentConfig _config;
    private readonly StatsCollector _statsCollector;
    private readonly MessageDispatcher _dispatcher;
    private readonly ILogger _logger;

    private ClientWebSocket? _webSocket;
    private CancellationTokenSource? _connectionCts;
    private Task? _connectionLoopTask;

    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private int _messageIdCounter = 1;
    private bool _isDisposed;

    public bool IsConnected => _webSocket != null && _webSocket.State == WebSocketState.Open;

    public AgentWebSocketClient(
        AgentConfig config,
        StatsCollector statsCollector,
        MessageDispatcher dispatcher,
        ILogger logger)
    {
        _config = config;
        _statsCollector = statsCollector;
        _dispatcher = dispatcher;
        _logger = logger;
    }

    /// <summary>
    /// Starts the background connection and reconnection supervisor loop.
    /// </summary>
    public void Start()
    {
        if (_connectionLoopTask != null) return;

        _connectionCts = new CancellationTokenSource();
        _connectionLoopTask = Task.Run(() => ConnectionSupervisorLoopAsync(_connectionCts.Token));
    }

    /// <summary>
    /// Generates next unique positive message ID for client-initiated messages.
    /// </summary>
    public int NextMessageId()
    {
        int id = Interlocked.Increment(ref _messageIdCounter);
        if (id <= 0) // Guard against overflow wrapping to negative numbers
        {
            Interlocked.Exchange(ref _messageIdCounter, 1);
            id = 1;
        }
        return id;
    }

    /// <summary>
    /// Thread-safe send of an AgentMessage over the WebSocket connection.
    /// </summary>
    public async ValueTask SendMessageAsync(AgentMessage message, CancellationToken cancellationToken = default)
    {
        if (!IsConnected || _webSocket == null)
        {
            return;
        }

        byte[] bytes = message.ToBytes();

        await _sendLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_webSocket.State == WebSocketState.Open)
            {
                await _webSocket.SendAsync(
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

    /// <summary>
    /// Converts http(s) URL to ws(s) if needed.
    /// </summary>
    public static Uri NormalizeWebSocketUri(string rawUrl)
    {
        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            rawUrl = "http://localhost:8080/cs2/cssharp";
        }

        string normalized = rawUrl.Trim();
        if (normalized.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
        {
            normalized = "ws://" + normalized[7..];
        }
        else if (normalized.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            normalized = "wss://" + normalized[8..];
        }

        return new Uri(normalized);
    }

    private async Task ConnectionSupervisorLoopAsync(CancellationToken stoppingToken)
    {
        int reconnectDelaySec = Math.Max(1, _config.ReconnectDelaySeconds);

        while (!stoppingToken.IsCancellationRequested && !_isDisposed)
        {
            try
            {
                var uri = NormalizeWebSocketUri(_config.ServerUrl);
                _logger.LogInformation("Connecting to agent server: {Uri}", uri);

                using var ws = new ClientWebSocket();
                _webSocket = ws;

                using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                connectCts.CancelAfter(TimeSpan.FromSeconds(15));

                await ws.ConnectAsync(uri, connectCts.Token).ConfigureAwait(false);
                _logger.LogInformation("WebSocket connected successfully to {Uri}", uri);

                // Send CONNECTION JSON message immediately after establishing connection
                await SendConnectionMessageAsync(stoppingToken).ConfigureAwait(false);

                // Run receive loop until disconnected
                await ReceiveLoopAsync(ws, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning("WebSocket error or disconnection: {Message}", ex.Message);
            }
            finally
            {
                CleanupCurrentSocket();
            }

            if (!stoppingToken.IsCancellationRequested && !_isDisposed)
            {
                _logger.LogInformation("Reconnecting in {Seconds}s...", reconnectDelaySec);
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(reconnectDelaySec), stoppingToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
    }

    private async Task SendConnectionMessageAsync(CancellationToken cancellationToken)
    {
        try
        {
            var payload = await _statsCollector.GetConnectPayloadAsync().ConfigureAwait(false);
            int msgId = NextMessageId();
            var msg = AgentMessage.CreateJson(msgId, MessageType.Connect, payload);

            _logger.LogInformation("Sending CONNECTION message (ID: {Id}) to server...", msgId);
            await SendMessageAsync(msg, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to send initial CONNECTION message");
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

            if (ms.Length >= AgentMessage.HeaderSize)
            {
                try
                {
                    var agentMessage = AgentMessage.FromBytes(ms.ToArray());
                    var responseMessage = await _dispatcher.DispatchAsync(agentMessage).ConfigureAwait(false);

                    if (responseMessage != null)
                    {
                        await SendMessageAsync(responseMessage, stoppingToken).ConfigureAwait(false);
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error deserializing or processing received WebSocket message");
                }
            }
            else
            {
                _logger.LogWarning("Received message shorter than header size ({Length} < {HeaderSize})", ms.Length, AgentMessage.HeaderSize);
            }
        }
    }

    private void CleanupCurrentSocket()
    {
        try
        {
            if (_webSocket != null)
            {
                if (_webSocket.State == WebSocketState.Open)
                {
                    _webSocket.Abort();
                }
                _webSocket.Dispose();
                _webSocket = null;
            }
        }
        catch
        {
            // Ignore
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_isDisposed) return;
        _isDisposed = true;

        _connectionCts?.Cancel();

        CleanupCurrentSocket();

        if (_connectionLoopTask != null)
        {
            try
            {
                await _connectionLoopTask.ConfigureAwait(false);
            }
            catch
            {
                // Ignore cancellation exceptions
            }
        }

        _sendLock.Dispose();
        _connectionCts?.Dispose();
    }
}
