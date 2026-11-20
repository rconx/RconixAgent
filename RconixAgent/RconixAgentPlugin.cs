using CounterStrikeSharp.API.Core;
using Microsoft.Extensions.Logging;
using RconixAgent.Config;
using RconixAgent.Game;
using RconixAgent.Logging;
using RconixAgent.Protocol.Models;

namespace RconixAgent;

public class RconixAgentPlugin : BasePlugin, IPluginConfig<AgentConfig>
{
    public override string ModuleName => "RconixAgent";
    public override string ModuleVersion => "1.0.0";
    public override string ModuleAuthor => "rconix.gg";
    public override string ModuleDescription => "CS2 remote server management and monitoring agent.";

    public AgentConfig Config { get; set; } = new();

    private Agent? _agent;

    public void OnConfigParsed(AgentConfig config)
    {
        Config = config;
    }

    public override void Load(bool hotReload)
    {
        IReadOnlyList<string> configErrors = Config.Validate();
        if (configErrors.Count > 0)
        {
            Logger.LogError(
                "RconixAgent is not started: the config is invalid.\n" +
                "  - {Errors}\n" +
                "Fix addons/counterstrikesharp/configs/plugins/RconixAgent/RconixAgent.json, then run 'css_plugins reload RconixAgent' or restart the server",
                string.Join("\n  - ", configErrors));
            // Stops the launch: css_plugins list then shows the plugin as unloaded, with this termination reason
            TerminateSelf($"Invalid config: {string.Join("; ", configErrors)}");
            return;
        }

        ILogger logger = new LevelFilteringLogger(Logger, Config.LogLevel);
        _agent = new Agent(new CounterStrikeSharpGameServer(this), Config, ModuleVersion, logger);
        _agent.Start();
    }

    public override void Unload(bool hotReload)
    {
        _agent?.ReportDisconnect(hotReload ? DisconnectReason.PluginReloaded : DisconnectReason.PluginUnloaded);
        _agent?.Dispose();
        _agent = null;
    }
}
