using CounterStrikeSharp.API.Core;
using RconixAgent.Protocol;
using RconixAgent.Protocol.Models;
using RconixAgent.Services;
using RconixAgent.Utils;

namespace RconixAgent;

/// <summary>
/// Handles player connect and disconnect game events, recording stats and forwarding them to the WebSocket server.
/// </summary>
public sealed class PlayerEventHandler
{
    private readonly BasePlugin _plugin;
    private readonly StatsCollector _statsCollector;
    private readonly AgentWebSocketClient _wsClient;
    private readonly PlayerRoleManager _roleManager;

    public PlayerEventHandler(BasePlugin plugin, StatsCollector statsCollector, AgentWebSocketClient wsClient,
        PlayerRoleManager roleManager)
    {
        _plugin = plugin;
        _statsCollector = statsCollector;
        _wsClient = wsClient;
        _roleManager = roleManager;
    }

    public void Register()
    {
        _plugin.RegisterEventHandler<EventPlayerConnectFull>(OnPlayerConnectFull);
        _plugin.RegisterEventHandler<EventPlayerDisconnect>(OnPlayerDisconnect);
    }

    private HookResult OnPlayerConnectFull(EventPlayerConnectFull @event, GameEventInfo info)
    {
        CCSPlayerController? player = @event.Userid;
        if (player == null || !player.IsValid)
        {
            return HookResult.Continue;
        }

        int slot = player.Slot;
        long connectedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        _statsCollector.RecordPlayerConnected(slot, connectedAt);

        PlayerConnectedEventPayload eventPayload = new PlayerConnectedEventPayload
        {
            Slot = slot,
            Nickname = player.PlayerName,
            SteamId = PlayerUtils.ResolveSteamId(player),
            IsBot = player.IsBot,
            IpAddress = player.IpAddress,
            Ping = player.Ping,
            Team = PlayerUtils.ResolvePlayerTeam(player),
            Timestamp = connectedAt
        };
        _wsClient.Send(MessageType.PlayerConnect, eventPayload);

        return HookResult.Continue;
    }

    private HookResult OnPlayerDisconnect(EventPlayerDisconnect @event, GameEventInfo info)
    {
        CCSPlayerController? player = @event.Userid;
        int slot = player != null && player.IsValid ? player.Slot : @event.Get<int>("userid");

        _statsCollector.RecordPlayerDisconnected(slot);
        if (player != null && player.IsValid && !player.IsBot)
        {
            _roleManager.Revoke(player.SteamID);
        }

        PlayerDisconnectedEventPayload eventPayload = new PlayerDisconnectedEventPayload
        {
            Slot = slot,
            Reason = @event.Reason,
            Timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
        };
        _wsClient.Send(MessageType.PlayerDisconnect, eventPayload);

        return HookResult.Continue;
    }
}
