using CounterStrikeSharp.API.Core;
using RconixAgent.Config;
using RconixAgent.Game;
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
        _agent = new Agent(new CounterStrikeSharpGameServer(this), Config, ModuleVersion, Logger);
        _agent.Start();
    }

    public override void Unload(bool hotReload)
    {
        _agent?.ReportDisconnect(hotReload ? DisconnectReason.PluginReloaded : DisconnectReason.PluginUnloaded);
        _agent?.Dispose();
        _agent = null;
    }
}
