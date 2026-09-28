using System;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Timers;
using Microsoft.Extensions.Logging;
using RconixAgent.Config;
using RconixAgent.Protocol;
using Timer = CounterStrikeSharp.API.Modules.Timers.Timer;

namespace RconixAgent.Services;

/// <summary>
/// Service that periodically collects server stats and sends REPORT messages to the WebSocket server.
/// </summary>
public sealed class PeriodicReportService : IDisposable
{
    private readonly BasePlugin _plugin;
    private readonly AgentConfig _config;
    private readonly StatsCollector _statsCollector;
    private readonly AgentWebSocketClient _wsClient;
    private readonly ILogger _logger;

    private Timer? _timer;

    public PeriodicReportService(
        BasePlugin plugin,
        AgentConfig config,
        StatsCollector statsCollector,
        AgentWebSocketClient wsClient,
        ILogger logger)
    {
        _plugin = plugin;
        _config = config;
        _statsCollector = statsCollector;
        _wsClient = wsClient;
        _logger = logger;
    }

    // TODO: handle server hibernation
    public void Start()
    {
        if (_config.ReportIntervalSeconds <= 0)
        {
            _logger.LogInformation("Periodic reporting disabled (ReportIntervalSeconds = {Seconds}).", _config.ReportIntervalSeconds);
            return;
        }

        // Timer callbacks run on the main game thread, so stats can be collected synchronously
        _timer = _plugin.AddTimer(_config.ReportIntervalSeconds, SendReport, TimerFlags.REPEAT);
    }

    private void SendReport()
    {
        if (!_wsClient.IsRegistered)
        {
            return;
        }

        try
        {
            var payload = _statsCollector.GetReportPayload();
            _ = _wsClient.SendMessageAsync(MessageType.Report, payload);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to send periodic report");
        }
    }

    public void Dispose()
    {
        _timer?.Kill();
        _timer = null;
    }
}
