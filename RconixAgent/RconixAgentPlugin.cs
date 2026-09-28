using System;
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
    private AgentWebSocketClient? _wsClient;
    private ConsoleLogService? _consoleLogService;
    private PeriodicReportService? _periodicReportService;

    public void OnConfigParsed(AgentConfig config)
    {
        Config = config;
    }

    public override void Load(bool hotReload)
    {
        Logger.LogInformation("Initializing RconixAgent (v{Version})...", ModuleVersion);

        // Initialize Services
        string gameDirectory = ResolveGameDirectory();
        _statsCollector = new StatsCollector(this, Config, gameDirectory);
        MessageDispatcher messageDispatcher = new MessageDispatcher(
            new ExecCommandHandler(this),
            new FileCommandHandler(this, Config, gameDirectory),
            new PluginCommandHandler(this, _statsCollector),
            Logger);

        // Initialize WebSocket Client; the CONNECT payload is gathered here since it requires the main game thread
        _wsClient = new AgentWebSocketClient(Config, _statsCollector.GetConnectPayload(), messageDispatcher, Logger);

        // Initialize and Start Console Log Streaming if enabled
        if (Config.SendConsoleLogs)
        {
            _consoleLogService = new ConsoleLogService(_wsClient, Logger);
            _consoleLogService.Start();
        }

        // Hook Player Connect & Disconnect Events
        RegisterEventHandler<EventPlayerConnectFull>(OnPlayerConnectFull);
        RegisterEventHandler<EventPlayerDisconnect>(OnPlayerDisconnect);

        // Start WebSocket Client Connection
        _wsClient.Start();

        // Start Periodic Reporting if configured
        _periodicReportService = new PeriodicReportService(this, Config, _statsCollector, _wsClient, Logger);
        _periodicReportService.Start();

        Logger.LogInformation("RconixAgent successfully loaded. Target Server URL: {Url}", Config.ServerUrl);
    }

    public override void Unload(bool hotReload)
    {
        Logger.LogInformation("Unloading RconixAgent...");

        // Stop periodic reporting
        _periodicReportService?.Dispose();
        _periodicReportService = null;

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
            Slot = slot,
            Nickname = player.PlayerName ?? "Unknown",
            SteamId = steamId,
            IpAddress = player.IpAddress ?? string.Empty
        };

        _ = _wsClient?.SendMessageAsync(MessageType.PlayerConnect, eventPayload);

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
            Slot = slot,
            Nickname = nickname,
            SteamId = steamId,
            IpAddress = player?.IpAddress ?? string.Empty,
            Reason = @event.Reason.ToString()
        };

        _ = _wsClient?.SendMessageAsync(MessageType.PlayerDisconnect, eventPayload);

        return HookResult.Continue;
    }

    /// <summary>
    /// Returns the game directory, falling back to the application base directory if it cannot be determined.
    /// </summary>
    private static string ResolveGameDirectory()
    {
        try
        {
            return Server.GameDirectory;
        }
        catch
        {
            return AppDomain.CurrentDomain.BaseDirectory;
        }
    }
}
