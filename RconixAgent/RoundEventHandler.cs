using CounterStrikeSharp.API.Core;
using RconixAgent.Protocol;
using RconixAgent.Protocol.Models;
using RconixAgent.Services;
using RconixAgent.Utils;

namespace RconixAgent;

/// <summary>
/// Handles round start game events, forwarding the round number and team scores to the WebSocket server.
/// </summary>
public sealed class RoundEventHandler
{
    private readonly BasePlugin _plugin;
    private readonly AgentWebSocketClient _wsClient;

    public RoundEventHandler(BasePlugin plugin, AgentWebSocketClient wsClient)
    {
        _plugin = plugin;
        _wsClient = wsClient;
    }

    public void Register()
    {
        _plugin.RegisterEventHandler<EventRoundStart>(OnRoundStart);
    }

    private HookResult OnRoundStart(EventRoundStart @event, GameEventInfo info)
    {
        RoundInfo? round = RoundUtils.GetCurrentRound();
        if (round != null)
        {
            _wsClient.Send(MessageType.RoundStart, round);
        }

        return HookResult.Continue;
    }
}
