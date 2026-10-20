using System;
using System.Threading.Tasks;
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
        StatsCollector statsCollector = new StatsCollector(this, Config, gameDirectory);

        // Initialize WebSocket Client; the CONNECT payload requires the main game thread, so it is gathered on the next world update (including during hibernation)
        _wsClient = new AgentWebSocketClient(Config, async () =>
        {
            Protocol.Models.ConnectPayload payload = await GatherOnNextWorldUpdate(statsCollector.GetConnectPayload).ConfigureAwait(false);
            statsCollector.CompleteConnectPayload(payload);
            return payload;
        }, Logger);
        MessageDispatcher messageDispatcher = new MessageDispatcher(
            new ExecCommandHandler(this, Config, _wsClient),
            new FileCommandHandler(this, Config, _wsClient, gameDirectory),
            Logger);

        // Initialize and Start Console Log Streaming if enabled
        if (Config.SendConsoleLogs)
        {
            _consoleLogService = new ConsoleLogService(_wsClient, Logger);
            _consoleLogService.Start();
        }

        // Hook Player Connect & Disconnect Events
        new PlayerEventHandler(this, statsCollector, _wsClient).Register();

        // Start Periodic Reporting if configured; subscribes to connection events, so it must precede the client start
        _periodicReportService = new PeriodicReportService(this, Config, statsCollector, _wsClient, Logger);
        _periodicReportService.Start();

        // Start WebSocket Client Connection; on server startup the game globals (map, max players, players, convars)
        // are not initialized until the first map loads, so connecting is deferred until then
        if (hotReload)
        {
            _wsClient.Start(messageDispatcher);
        }
        else
        {
            RegisterListener<Listeners.OnMapStart>(_ => _wsClient?.Start(messageDispatcher));
        }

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
        _wsClient?.Dispose();
        _wsClient = null;

        Logger.LogInformation("RconixAgent unloaded.");
    }

    /// <summary>
    /// Runs the given function on the main game thread during the next world update (including during hibernation) and returns its result.
    /// </summary>
    private static Task<T> GatherOnNextWorldUpdate<T>(Func<T> func)
    {
        TaskCompletionSource<T> tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Server.NextWorldUpdate(() =>
        {
            try
            {
                tcs.SetResult(func());
            }
            catch (Exception ex)
            {
                tcs.SetException(ex);
            }
        });
        return tcs.Task;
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
