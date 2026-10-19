using System;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Timers;
using Microsoft.Extensions.Logging;
using RconixAgent.Config;
using RconixAgent.Protocol;
using RconixAgent.Protocol.Models;
using Timer = CounterStrikeSharp.API.Modules.Timers.Timer;

namespace RconixAgent.Services;

/// <summary>
/// Service that periodically collects server stats and sends REPORT messages to the WebSocket server.
/// Reporting starts with an immediate REPORT once the agent registers with the server and stops on disconnect.
/// </summary>
public sealed class PeriodicReportService : IDisposable
{
    private readonly BasePlugin _plugin;
    private readonly AgentConfig _config;
    private readonly StatsCollector _statsCollector;
    private readonly TickTimeTracker _tickTimeTracker;
    private readonly AgentWebSocketClient _wsClient;
    private readonly ILogger _logger;

    private Timer? _timer;
    private volatile bool _isDisposed;

    public PeriodicReportService(
        BasePlugin plugin,
        AgentConfig config,
        StatsCollector statsCollector,
        TickTimeTracker tickTimeTracker,
        AgentWebSocketClient wsClient,
        ILogger logger)
    {
        _plugin = plugin;
        _config = config;
        _statsCollector = statsCollector;
        _tickTimeTracker = tickTimeTracker;
        _wsClient = wsClient;
        _logger = logger;
    }

    // TODO: handle server hibernation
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

    // Connection events are raised on background threads; timers and stats collection require the main game thread
    private void OnRegistered(object? sender, EventArgs e) => Server.NextFrame(StartTimer);

    private void OnDisconnected(object? sender, EventArgs e) => Server.NextFrame(StopTimer);

    private void StartTimer()
    {
        if (_isDisposed || !_wsClient.IsRegistered)
        {
            return;
        }

        StopTimer();
        // The immediate report must not include ticks or traffic from an earlier connection.
        _tickTimeTracker.StartCollection();
        _statsCollector.ResetNetworkUsage();
        SendReport();

        // Timer callbacks run on the main game thread, so stats can be collected synchronously
        _timer = _plugin.AddTimer(_config.ReportIntervalSeconds, SendReport, TimerFlags.REPEAT);
    }

    private void StopTimer()
    {
        _timer?.Kill();
        _timer = null;
        _tickTimeTracker.StopCollection();
    }

    private void SendReport()
    {
        if (!_wsClient.IsRegistered)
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
    }
}
