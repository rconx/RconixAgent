using System;
using System.Threading;
using System.Threading.Tasks;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Core.Attributes.Registration;
using Microsoft.Extensions.Logging;
using RconixAgent.Config;
using RconixAgent.Handlers;
using RconixAgent.Protocol;
using RconixAgent.Protocol.Models;
using RconixAgent.Services;

namespace RconixAgent;

public class RconixAgentPlugin : BasePlugin, IPluginConfig<AgentConfig>
{
    public override string ModuleName => "RconixAgent";
    public override string ModuleVersion => "1.0.0";
    public override string ModuleAuthor => "rconix";
    public override string ModuleDescription => "CS2 remote server management and monitoring agent.";

    public AgentConfig Config { get; set; } = new();

    private StatsCollector? _statsCollector;
    private MessageDispatcher? _messageDispatcher;
    private AgentWebSocketClient? _wsClient;
    private ConsoleLogService? _consoleLogService;

    private CancellationTokenSource? _periodicReportCts;
    private Task? _periodicReportTask;

    public void OnConfigParsed(AgentConfig config)
    {
        Config = config;
    }

    public override void Load(bool hotReload)
    {
        // Record main thread ID and game directory for thread-safe native access
        ThreadDispatcher.MainThreadId = Environment.CurrentManagedThreadId;
        try
        {
            ThreadDispatcher.GameDirectory = Server.GameDirectory;
        }
        catch
        {
            ThreadDispatcher.GameDirectory = AppDomain.CurrentDomain.BaseDirectory;
        }

        Logger.LogInformation("Initializing RconixAgent (v{Version})...", ModuleVersion);

        // Initialize Services
        _statsCollector = new StatsCollector(this, Config);
        _messageDispatcher = new MessageDispatcher(Logger);

        // Register Command Handlers
        _messageDispatcher.RegisterHandler(new ExecCommandHandler(this));
        _messageDispatcher.RegisterHandler(new FileCommandHandler(this, Config));
        _messageDispatcher.RegisterHandler(new PluginCommandHandler(this, _statsCollector));

        // Initialize WebSocket Client
        _wsClient = new AgentWebSocketClient(Config, _statsCollector, _messageDispatcher, Logger);

        // Initialize and Start Console Log Streaming
        _consoleLogService = new ConsoleLogService(Config, async msg =>
        {
            if (_wsClient != null)
            {
                await _wsClient.SendMessageAsync(msg).ConfigureAwait(false);
            }
        }, Logger);
        _consoleLogService.Start();

        // Hook Player Connect & Disconnect Events
        RegisterEventHandler<EventPlayerConnectFull>(OnPlayerConnectFull);
        RegisterEventHandler<EventPlayerDisconnect>(OnPlayerDisconnect);

        // Start WebSocket Client Connection
        _wsClient.Start();

        // Start Periodic Reporting Timer if configured
        StartPeriodicReportLoop();

        Logger.LogInformation("RconixAgent successfully loaded. Target Server URL: {Url}", Config.ServerUrl);
    }

    public override void Unload(bool hotReload)
    {
        Logger.LogInformation("Unloading RconixAgent...");

        // Stop periodic reporter
        StopPeriodicReportLoop();

        // Stop console log capture
        _consoleLogService?.Dispose();
        _consoleLogService = null;

        // Disconnect WebSocket
        if (_wsClient != null)
        {
            try
            {
                _wsClient.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                Logger.LogWarning(ex, "Error while stopping WebSocket client during unload");
            }
            _wsClient = null;
        }

        Logger.LogInformation("RconixAgent unloaded.");
    }

    private HookResult OnPlayerConnectFull(EventPlayerConnectFull @event, GameEventInfo info)
    {
        var player = @event.Userid;
        if (player == null || !player.IsValid)
        {
            return HookResult.Continue;
        }

        int slot = player.Slot;
        _statsCollector?.RecordPlayerConnected(slot);

        string steamId = player.AuthorizedSteamID?.SteamId64.ToString() 
                         ?? (player.SteamID != 0 ? player.SteamID.ToString() : (player.IsBot ? "BOT" : "UNKNOWN"));

        var eventPayload = new PlayerEventPayload
        {
            EventType = "connect",
            Slot = slot,
            Nickname = player.PlayerName ?? "Unknown",
            SteamId = steamId,
            IpAddress = player.IpAddress ?? string.Empty
        };

        if (_wsClient != null)
        {
            int msgId = _wsClient.NextMessageId();
            var msg = AgentMessage.CreateJson(msgId, MessageType.PlayerConnect, eventPayload);
            _ = _wsClient.SendMessageAsync(msg);
        }

        return HookResult.Continue;
    }

    private HookResult OnPlayerDisconnect(EventPlayerDisconnect @event, GameEventInfo info)
    {
        var player = @event.Userid;
        int slot = player != null && player.IsValid ? player.Slot : @event.Playerid;

        _statsCollector?.RecordPlayerDisconnected(slot);

        string steamId = "UNKNOWN";
        if (player?.AuthorizedSteamID != null)
        {
            steamId = player.AuthorizedSteamID.SteamId64.ToString();
        }
        else if (player != null && player.SteamID != 0)
        {
            steamId = player.SteamID.ToString();
        }
        else if (@event.Xuid != 0)
        {
            steamId = @event.Xuid.ToString();
        }

        string nickname = player?.PlayerName ?? @event.Name ?? "Unknown";

        var eventPayload = new PlayerEventPayload
        {
            EventType = "disconnect",
            Slot = slot,
            Nickname = nickname,
            SteamId = steamId,
            IpAddress = player?.IpAddress ?? string.Empty,
            Reason = @event.Reason.ToString()
        };

        if (_wsClient != null)
        {
            int msgId = _wsClient.NextMessageId();
            var msg = AgentMessage.CreateJson(msgId, MessageType.PlayerDisconnect, eventPayload);
            _ = _wsClient.SendMessageAsync(msg);
        }

        return HookResult.Continue;
    }

    private void StartPeriodicReportLoop()
    {
        if (Config.ReportIntervalSeconds <= 0)
        {
            Logger.LogInformation("Periodic reporting disabled (ReportIntervalSeconds = {Seconds}).", Config.ReportIntervalSeconds);
            return;
        }

        _periodicReportCts = new CancellationTokenSource();
        var token = _periodicReportCts.Token;

        _periodicReportTask = Task.Run(async () =>
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(Config.ReportIntervalSeconds), token).ConfigureAwait(false);

                    if (_wsClient == null || !_wsClient.IsConnected || _statsCollector == null)
                    {
                        continue;
                    }

                    // Safely gather game stats on game thread
                    var payload = await _statsCollector.GetReportPayloadAsync().ConfigureAwait(false);
                    int msgId = _wsClient.NextMessageId();
                    var msg = AgentMessage.CreateJson(msgId, MessageType.Report, payload);

                    await _wsClient.SendMessageAsync(msg, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    Logger.LogError(ex, "Failed to send periodic report");
                }
            }
        }, token);
    }

    private void StopPeriodicReportLoop()
    {
        if (_periodicReportCts != null)
        {
            _periodicReportCts.Cancel();
            try
            {
                _periodicReportTask?.Wait(TimeSpan.FromSeconds(2));
            }
            catch
            {
                // Ignore
            }
            _periodicReportCts.Dispose();
            _periodicReportCts = null;
        }
    }
}
