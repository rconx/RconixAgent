using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.ValveConstants.Protobuf;
using Microsoft.Extensions.Logging;
using RconixAgent.Protocol;
using RconixAgent.Protocol.Models;
using RconixAgent.Services;

namespace RconixAgent.Handlers;

/// <summary>
/// Handles player management messages (KICK_PLAYER, GRANT_ROLE) received from the WebSocket server.
/// </summary>
public sealed class PlayerCommandHandler
{
    private readonly BasePlugin _plugin;
    private readonly PlayerRoleManager _roleManager;

    public PlayerCommandHandler(BasePlugin plugin, PlayerRoleManager roleManager)
    {
        _plugin = plugin;
        _roleManager = roleManager;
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

    public void HandleGrantRole(AgentMessage message)
    {
        GrantRoleRequest? req = message.GetPayloadAsJsonSafe<GrantRoleRequest>();
        if (req == null || req.SteamId == 0)
        {
            _plugin.Logger.LogWarning("Failed to parse GRANT_ROLE request: {Body}", message.GetPayloadAsString());
            return;
        }

        // Admin data and player entities must be accessed on the main game thread
        Server.NextWorldUpdate(() => GrantRole(req.SteamId, req.Role));
    }

    private void GrantRole(ulong steamId, string? role)
    {
        if (role != null && Utilities.GetPlayerFromSteamId64(steamId) is not { IsValid: true })
        {
            _plugin.Logger.LogWarning("Cannot grant role {Role} to player {SteamId}: player is not on the server", role, steamId);
            return;
        }

        _roleManager.Grant(steamId, role);
    }

    private void KickPlayer(ulong steamId, string? reason)
    {
        CCSPlayerController? player = Utilities.GetPlayerFromSteamId64(steamId);
        if (player == null || !player.IsValid)
        {
            _plugin.Logger.LogWarning("Cannot kick player {SteamId}: player is not on the server", steamId);
            return;
        }

        NetworkDisconnectionReason? disconnectionReason = ToDisconnectionReason(reason);
        player.Disconnect(disconnectionReason ?? NetworkDisconnectionReason.NETWORK_DISCONNECT_KICKED);

        if (disconnectionReason.HasValue)
        {
            _plugin.Logger.LogInformation("Kicked player {SteamId}. Reason: {Reason}", steamId, reason);
        }
        else
        {
            _plugin.Logger.LogWarning("Kicked player {SteamId} due to reason: {Reason} (the reason is unknown, you might want to update the agent)", steamId, reason);
        }
    }

    private static NetworkDisconnectionReason? ToDisconnectionReason(string? reason)
    {
        return reason switch
        {
            KickReason.KICKED => NetworkDisconnectionReason.NETWORK_DISCONNECT_KICKED,
            KickReason.BANNED => NetworkDisconnectionReason.NETWORK_DISCONNECT_KICKBANADDED,
            _ => null
        };
    }
}
