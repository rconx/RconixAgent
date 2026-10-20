using System;
using System.Threading;
using System.Threading.Tasks;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using Microsoft.Extensions.Logging;
using RconixAgent.Config;
using RconixAgent.Protocol;
using RconixAgent.Protocol.Models;

namespace RconixAgent.Services;

/// <summary>
/// Service that periodically collects server stats and sends REPORT messages to the WebSocket server.
/// The first REPORT is sent one configured interval after registration; reporting stops on disconnect.
/// </summary>
public sealed class PeriodicReportService : IDisposable
{
    private readonly AgentConfig _config;
    private readonly StatsCollector _statsCollector;
    private readonly AgentWebSocketClient _wsClient;
    private readonly ILogger _logger;

    private readonly ElapsedReportTimer _timer;
    private int _connectionVersion;
    private int _reportingVersion;
    private Task _backgroundWork = Task.CompletedTask;
    private CancellationTokenSource? _sessionCancellation;
    private volatile bool _isDisposed;

    public PeriodicReportService(
        BasePlugin plugin,
        AgentConfig config,
        StatsCollector statsCollector,
        AgentWebSocketClient wsClient,
        ILogger logger)
    {
        _config = config;
        _statsCollector = statsCollector;
        _wsClient = wsClient;
        _logger = logger;
        _timer = new ElapsedReportTimer(TimeSpan.FromSeconds(config.ReportIntervalSeconds),
            Server.NextWorldUpdate, SendReport);
    }

    /// <summary>
    /// Subscribes to connection events. Must be called before the WebSocket client is started.
    /// </summary>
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

    // Connection events run on background threads. Ignore callbacks superseded by a later event.
    private void OnRegistered(object? sender, EventArgs e) => QueueConnectionChange(StartTimer);

    private void OnDisconnected(object? sender, EventArgs e) => QueueConnectionChange(StopTimer);

    private void QueueConnectionChange(Action callback)
    {
        int version = Interlocked.Increment(ref _connectionVersion);
        Server.NextWorldUpdate(() =>
        {
            if (!_isDisposed && version == Volatile.Read(ref _connectionVersion))
            {
                callback();
            }
        });
    }

    private void StartTimer()
    {
        if (_isDisposed || !_wsClient.IsRegistered)
        {
            return;
        }

        StopTimer();
        _statsCollector.Reset();
        _reportingVersion = Volatile.Read(ref _connectionVersion);
        int version = _reportingVersion;
        _sessionCancellation = new CancellationTokenSource();
        Task previousWork = _backgroundWork;
        _backgroundWork = Task.Run(async () =>
        {
            // Serialize network baselines and samples, including across reconnects.
            try
            {
                await previousWork.ConfigureAwait(false);
                if (IsCurrentSession(version))
                {
                    _statsCollector.ResetSystemCollection();
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to initialize system reporting baseline");
            }
        }, CancellationToken.None);

        // Elapsed time keeps advancing in hibernation; collection still runs on the game thread.
        _timer.Start();
    }

    private void StopTimer()
    {
        _timer.Stop();
        _sessionCancellation?.Cancel();
        _sessionCancellation?.Dispose();
        _sessionCancellation = null;
        _statsCollector.StopCollection();
    }

    private bool IsCurrentSession(int version) =>
        !_isDisposed && _wsClient.IsRegistered && version == Volatile.Read(ref _connectionVersion);

    private void SendReport()
    {
        if (_isDisposed || !_wsClient.IsRegistered || _reportingVersion != Volatile.Read(ref _connectionVersion))
        {
            return;
        }

        if (!_backgroundWork.IsCompleted)
        {
            _logger.LogWarning("Skipping report because the previous system sample or send is still running.");
            return;
        }

        try
        {
            // Copy engine-owned data only. Never pass native entities to the background worker.
            ReportPayload payload = _statsCollector.GetReportPayload();
            int version = _reportingVersion;
            CancellationToken token = _sessionCancellation!.Token;
            _backgroundWork = Task.Run(async () =>
            {
                try
                {
                    if (!IsCurrentSession(version))
                    {
                        return;
                    }

                    _statsCollector.CompleteReportPayload(payload);
                    if (IsCurrentSession(version))
                    {
                        await _wsClient.SendAsync(MessageType.Report, payload, token).ConfigureAwait(false);
                    }
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    // A disconnected or unloaded session must not finish sending its report.
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to complete periodic report");
                }
            }, CancellationToken.None);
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
        _timer.Dispose();
    }
}
