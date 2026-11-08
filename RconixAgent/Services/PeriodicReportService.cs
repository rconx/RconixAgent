using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using RconixAgent.Config;
using RconixAgent.Game;
using RconixAgent.Protocol;
using RconixAgent.Protocol.Models;

namespace RconixAgent.Services;

/// <summary>
/// Sends reports at the configured elapsed-time interval, starting after registration.
/// Collection and sending run on timer threads; StatsCollector dispatches game-state reads.
/// </summary>
public sealed class PeriodicReportService : IDisposable
{
    private static readonly TimeSpan MemorySampleInterval = TimeSpan.FromSeconds(5);

    private readonly AgentConfig _config;
    private readonly StatsCollector _statsCollector;
    private readonly AgentWebSocketClient _wsClient;
    private readonly IGameServer _game;
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _collectionLock = new(1, 1);
    private Timer? _timer;
    private Timer? _memorySampleTimer;
    private CancellationTokenSource? _sessionCancellation;
    private int _connectionVersion;
    private volatile bool _isDisposed;

    public PeriodicReportService(AgentConfig config, StatsCollector statsCollector,
        AgentWebSocketClient wsClient, IGameServer game, ILogger logger)
    {
        _config = config;
        _statsCollector = statsCollector;
        _wsClient = wsClient;
        _game = game;
        _logger = logger;
    }

    public void Start()
    {
        if (_config.ReportIntervalSeconds <= 0)
        {
            _logger.LogInformation("Periodic reporting disabled (ReportIntervalSeconds = {Seconds}).", _config.ReportIntervalSeconds);
            return;
        }

        _wsClient.Registered += OnRegistered;
        _wsClient.Disconnected += OnDisconnected;
    }

    private void OnRegistered(object? sender, EventArgs e)
    {
        // Raised on the receiving thread of the connection that has just been registered, so this is that connection,
        // unless it has already been lost again
        AgentConnection? connection = _wsClient.RegisteredConnection;
        if (connection != null)
        {
            QueueConnectionChange(() => StartTimer(connection));
        }
    }

    private void OnDisconnected(object? sender, EventArgs e) => QueueConnectionChange(StopTimer);

    private void QueueConnectionChange(Action callback)
    {
        int version = Interlocked.Increment(ref _connectionVersion);
        _game.RunOnGameThread(() =>
        {
            if (!_isDisposed && version == Volatile.Read(ref _connectionVersion))
            {
                callback();
            }
        });
    }

    /// <summary>
    /// Starts reporting on the given connection; its reports are never sent on a later connection.
    /// </summary>
    private void StartTimer(AgentConnection connection)
    {
        if (_isDisposed || !connection.IsActive)
        {
            return;
        }

        StopTimer();
        _statsCollector.Reset();
        _sessionCancellation = new CancellationTokenSource();
        CancellationToken token = _sessionCancellation.Token;
        int version = Volatile.Read(ref _connectionVersion);
        // Prime network counters off-thread, serialized with any previous session's collection.
        Task baseline = Task.Run(async () =>
        {
            await _collectionLock.WaitAsync(token).ConfigureAwait(false);
            try
            {
                token.ThrowIfCancellationRequested();
                _statsCollector.ResetSystemCollection();
            }
            finally
            {
                _collectionLock.Release();
            }
        }, token);
        TimeSpan interval = TimeSpan.FromSeconds(_config.ReportIntervalSeconds);
        _timer = new Timer(state => _ = SendReportAsync(connection, baseline, version, token), null, interval, interval);
        _memorySampleTimer = new Timer(state => _statsCollector.SampleMemory(), null, MemorySampleInterval,
            MemorySampleInterval);
    }

    private void StopTimer()
    {
        _timer?.Dispose();
        _timer = null;
        _memorySampleTimer?.Dispose();
        _memorySampleTimer = null;
        _sessionCancellation?.Cancel();
        _sessionCancellation?.Dispose();
        _sessionCancellation = null;
        _statsCollector.StopCollection();
    }

    private async Task SendReportAsync(AgentConnection connection, Task baseline, int version, CancellationToken token)
    {
        if (_isDisposed || !connection.IsActive || version != Volatile.Read(ref _connectionVersion) ||
            token.IsCancellationRequested || !baseline.IsCompleted)
        {
            return;
        }

        try
        {
            // Skip a tick if collection or sending is still in progress; never queue a backlog.
            if (!await _collectionLock.WaitAsync(0, token).ConfigureAwait(false))
            {
                return;
            }

            try
            {
                await baseline.ConfigureAwait(false);
                ReportPayload payload = await _statsCollector.GetReportPayload(token).ConfigureAwait(false);
                if (version == Volatile.Read(ref _connectionVersion))
                {
                    await connection.SendAsync(MessageType.Report, payload, token).ConfigureAwait(false);
                }
            }
            finally
            {
                _collectionLock.Release();
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Disconnect or unload cancelled this reporting session.
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to send periodic report");
        }
    }

    public void Dispose()
    {
        _isDisposed = true;
        _wsClient.Registered -= OnRegistered;
        _wsClient.Disconnected -= OnDisconnected;
        StopTimer();
    }
}
