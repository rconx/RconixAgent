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

    public PlayerEventHandler(BasePlugin plugin, StatsCollector statsCollector, AgentWebSocketClient wsClient)
    {
        _plugin = plugin;
        _statsCollector = statsCollector;
        _wsClient = wsClient;
    }

    public void Register()
    {
        _plugin.RegisterEventHandler<EventPlayerConnectFull>(OnPlayerConnectFull);
        _plugin.RegisterEventHandler<EventPlayerDisconnect>(OnPlayerDisconnect);
    }

    private HookResult OnPlayerConnectFull(EventPlayerConnectFull @event, GameEventInfo info)
    {
        var player = @event.Userid;
        if (player == null || !player.IsValid)
        {
            return HookResult.Continue;
        }

        int slot = player.Slot;
        _statsCollector.RecordPlayerConnected(slot);

        var eventPayload = new PlayerConnectedEventPayload
        {
            Slot = slot,
            Nickname = player.PlayerName ?? "Unknown",
            SteamId = PlayerUtils.ResolveSteamId(player),
            IpAddress = player.IpAddress ?? string.Empty,
            Timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
        };
        _ = _wsClient.SendAsync(MessageType.PlayerConnect, eventPayload);

        return HookResult.Continue;
    }

    private HookResult OnPlayerDisconnect(EventPlayerDisconnect @event, GameEventInfo info)
    {
        var player = @event.Userid;
        int slot = player != null && player.IsValid ? player.Slot : @event.Playerid;

        _statsCollector.RecordPlayerDisconnected(slot);

        var eventPayload = new PlayerDisconnectedEventPayload
        {
            Slot = slot,
            SteamId = PlayerUtils.ResolveSteamId(player),
            Reason = @event.Reason.ToString(),
            Timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
        };
        _ = _wsClient.SendAsync(MessageType.PlayerDisconnect, eventPayload);

        return HookResult.Continue;
    }
}
