using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Events;
using RconixAgent.Protocol;
using RconixAgent.Protocol.Models;
using RconixAgent.Services;
using RconixAgent.Utils;

namespace RconixAgent;

/// <summary>
/// Handles player chat game events (all and team chat), forwarding them to the WebSocket server.
/// </summary>
public sealed class PlayerChatHandler
{
    private readonly BasePlugin _plugin;
    private readonly AgentWebSocketClient _wsClient;

    public PlayerChatHandler(BasePlugin plugin, AgentWebSocketClient wsClient)
    {
        _plugin = plugin;
        _wsClient = wsClient;
    }

    public void Register()
    {
        _plugin.RegisterEventHandler<EventPlayerChat>(OnPlayerChat);
    }

    private HookResult OnPlayerChat(EventPlayerChat @event, GameEventInfo info)
    {
        CCSPlayerController? player = Utilities.GetPlayerFromUserid(@event.Userid);
        if (player == null || !player.IsValid || player.IsBot)
        {
            return HookResult.Continue;
        }

        string message = @event.Text;
        if (string.IsNullOrWhiteSpace(message))
        {
            return HookResult.Continue;
        }

        PlayerChatMessagePayload payload = new PlayerChatMessagePayload
        {
            SteamId = PlayerUtils.ResolveSteamId64(player),
            Nickname = player.PlayerName,
            Team = PlayerUtils.ResolvePlayerTeam(player),
            ChatType = @event.Teamonly ? PlayerChatType.TEAM : PlayerChatType.ALL,
            Message = message,
            Timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
        };
        _wsClient.Send(MessageType.PlayerChat, payload);

        return HookResult.Continue;
    }
}
