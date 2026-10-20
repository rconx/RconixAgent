using System;
using System.Threading;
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

        // Elapsed time keeps advancing in hibernation; collection still runs on the game thread.
        _timer.Start();
    }

    private void StopTimer()
    {
        _timer.Stop();
        _statsCollector.StopCollection();
    }

    private void SendReport()
    {
        if (_isDisposed || !_wsClient.IsRegistered || _reportingVersion != Volatile.Read(ref _connectionVersion))
        {
            return;
        }

        try
        {
            ReportPayload payload = _statsCollector.GetReportPayload();
            _wsClient.Send(MessageType.Report, payload);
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
