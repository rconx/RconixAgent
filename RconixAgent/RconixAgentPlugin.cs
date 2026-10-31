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
        MessageDispatcher messageDispatcher = new MessageDispatcher(
            new PlayerCommandHandler(this),
            Logger);

        // Hook Player Connect & Disconnect Events
        new PlayerEventHandler(this, statsCollector, _wsClient).Register();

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

        // Disconnect WebSocket
        _wsClient?.Dispose();
        _wsClient = null;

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
