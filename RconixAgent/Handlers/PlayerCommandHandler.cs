using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.ValveConstants.Protobuf;
using Microsoft.Extensions.Logging;
using RconixAgent.Protocol;
using RconixAgent.Protocol.Models;

namespace RconixAgent.Handlers;

/// <summary>
/// Handles player management messages (KICK_PLAYER) received from the WebSocket server.
/// </summary>
public sealed class PlayerCommandHandler
{
    private readonly BasePlugin _plugin;

    public PlayerCommandHandler(BasePlugin plugin)
    {
        _plugin = plugin;
    }

    public void HandleKickPlayer(AgentMessage message)
    {
        KickPlayerRequest? req = message.GetPayloadAsJsonSafe<KickPlayerRequest>();
        if (req == null || req.SteamId == 0)
        {
            _plugin.Logger.LogWarning("Failed to parse KICK_PLAYER request: {Body}", message.GetPayloadAsString());
            return;
        }

        // Player entities and server commands must be accessed on the main game thread
        Server.NextWorldUpdate(() => KickPlayer(req.SteamId, req.Reason));
    }

    private void KickPlayer(ulong steamId, KickReason reason)
    {
        CCSPlayerController? player = Utilities.GetPlayerFromSteamId64(steamId);
        if (player == null || !player.IsValid)
        {
            _plugin.Logger.LogWarning("Cannot kick player {SteamId}: player is not on the server", steamId);
            return;
        }

        player.Disconnect(ToDisconnectionReason(reason));

        _plugin.Logger.LogInformation("Kicked player {SteamId}. Reason: {Reason}", steamId, reason);
    }

    private static NetworkDisconnectionReason ToDisconnectionReason(KickReason reason)
    {
        return reason switch
        {
            KickReason.KICKED => NetworkDisconnectionReason.NETWORK_DISCONNECT_KICKED,
            KickReason.BANNED => NetworkDisconnectionReason.NETWORK_DISCONNECT_KICKBANADDED,
            _ => NetworkDisconnectionReason.NETWORK_DISCONNECT_KICKED
        };
    }
}
