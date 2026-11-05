using System;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Core.Attributes.Registration;
using Microsoft.Extensions.Logging;
using RconixAgent.Config;
using RconixAgent.Handlers;
using RconixAgent.Services;

namespace RconixAgent;

public class RconixAgentPlugin : BasePlugin, IPluginConfig<AgentConfig>
{
    public override string ModuleName => "RconixAgent";
    public override string ModuleVersion => "1.0.0";
    public override string ModuleAuthor => "rconix";
    public override string ModuleDescription => "CS2 remote server management and monitoring agent.";

    public AgentConfig Config { get; set; } = new();

    private AgentWebSocketClient? _wsClient;
    private PeriodicReportService? _periodicReportService;
    private PlayerRoleManager? _roleManager;
    private PlayerCommandHandler? _playerCommandHandler;

    public void OnConfigParsed(AgentConfig config)
    {
        Config = config;
    }

    public override void Load(bool hotReload)
    {
        Logger.LogInformation("Initializing RconixAgent (v{Version})...", ModuleVersion);

        if (!Config.IsAuthTokenConfigured)
        {
            Logger.LogError(
                "RconixAgent is not connected: no auth token configured.\n" +
                "Set up the agent:\n" +
                "  1. Get an auth token for your server at https://rconix.gg\n" +
                "  2. Paste it into the \"AuthToken\" field of addons/counterstrikesharp/configs/plugins/RconixAgent/RconixAgent.json\n" +
                "  3. Run 'css_plugins reload RconixAgent' or restart the server");
            return;
        }

        // Initialize Services
        string gameDirectory = ResolveGameDirectory();
        StatsCollector statsCollector = new StatsCollector(this, Config, gameDirectory);

        // Initialize WebSocket Client; the CONNECT payload requires the main game thread, so it is gathered on the next world update (including during hibernation)
        _wsClient = new AgentWebSocketClient(Config, statsCollector, Logger);
        _roleManager = new PlayerRoleManager(Config, new CounterStrikeSharpPlayerAdmin(), Logger);
        _playerCommandHandler = new PlayerCommandHandler(this, _roleManager);
        RconCommandHandler rconCommandHandler = new RconCommandHandler(Config, ConVarRconPassword.Instance, _wsClient.Send, Logger);
        MessageDispatcher messageDispatcher = new MessageDispatcher(_playerCommandHandler, rconCommandHandler, Logger);

        // Roles are only trusted while connected: they are revoked when the connection is lost and sent again on reconnect
        _wsClient.Disconnected += _playerCommandHandler.OnDisconnected;

        // Hook Player Connect & Disconnect Events; disconnecting players lose the role granted to them
        new PlayerEventHandler(this, statsCollector, _wsClient, _roleManager).Register();

        // Hook Round Start Events
        new RoundEventHandler(this, _wsClient).Register();

        // Hook Player Chat Messages
        new PlayerChatHandler(this, _wsClient).Register();

        // Start Periodic Reporting if configured; subscribes to connection events, so it must precede the client start
        _periodicReportService = new PeriodicReportService(Config, statsCollector, _wsClient, Logger);
        _periodicReportService.Start();

        // Start WebSocket Client Connection; the CONNECT message is held until the first map loads
        _wsClient.Start(messageDispatcher);

        Logger.LogInformation("RconixAgent successfully loaded. Target Server URL: {Url}", Config.ServerUrl);
    }

    public override void Unload(bool hotReload)
    {
        Logger.LogInformation("Unloading RconixAgent...");

        // Stop periodic reporting
        _periodicReportService?.Dispose();
        _periodicReportService = null;

        // Disconnect WebSocket; roles are revoked below, so the disconnect must not queue another revocation
        if (_wsClient != null && _playerCommandHandler != null)
        {
            _wsClient.Disconnected -= _playerCommandHandler.OnDisconnected;
        }
        _playerCommandHandler = null;
        _wsClient?.Dispose();
        _wsClient = null;

        // Revoke granted roles, so a reloaded agent does not leave stale admin permissions behind
        _roleManager?.RevokeAll();
        _roleManager = null;

        Logger.LogInformation("RconixAgent unloaded.");
    }

    /// <summary>
    /// Returns the game directory, falling back to the application base directory if it cannot be determined.
    /// </summary>
    private string ResolveGameDirectory()
    {
        try
        {
            string gameDirectory = Server.GameDirectory;
            if (!string.IsNullOrWhiteSpace(gameDirectory))
            {
                return gameDirectory;
            }
        }
        catch (Exception ex)
        {
            Logger.LogWarning(ex, "Failed to resolve game directory");
        }

        string fallbackDirectory = AppDomain.CurrentDomain.BaseDirectory;
        Logger.LogWarning("Game directory is unavailable, falling back to {Directory}", fallbackDirectory);
        return fallbackDirectory;
    }
}
