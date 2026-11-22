using System.Globalization;
using CounterStrikeSharp.API.ValveConstants.Protobuf;
using Microsoft.Extensions.Logging;
using RconixAgent.Config;
using RconixAgent.Game;
using RconixAgent.Logging;
using RconixAgent.Protocol;
using RconixAgent.Protocol.Models;
using RconixAgent.Services;

namespace RconixAgent.Handlers;

/// <summary>
/// Handles player management messages (KICK_PLAYER, GRANT_ROLE) received from the WebSocket server.
/// Called on the WebSocket receiving thread, where requests are parsed and validated; the player lookups, kicks and
/// admin data and language changes are posted to the main game thread, which also logs their outcome. A kick or grant still queued
/// once the connection that requested it is lost is dropped; revocations always run, as they only take access away.
/// </summary>
public sealed class PlayerCommandHandler
{
    private readonly IGameServer _game;
    private readonly AgentConfig _config;
    private readonly PlayerRoleManager _roleManager;
    private readonly BannedPlayersCache _bannedPlayers;
    private readonly ILogger _logger;

    public PlayerCommandHandler(IGameServer game, AgentConfig config, PlayerRoleManager roleManager,
        BannedPlayersCache bannedPlayers, ILogger logger)
    {
        _game = game;
        _config = config;
        _roleManager = roleManager;
        _bannedPlayers = bannedPlayers;
        _logger = logger;
    }

    public void HandleKickPlayer(IAgentConnection connection, AgentMessage message)
    {
        KickPlayerRequest? req = message.GetPayloadAsJsonSafe<KickPlayerRequest>();
        if (req == null || req.SteamId == 0)
        {
            _logger.LogWarning("Failed to parse KICK_PLAYER request: {Body}", message.GetPayloadAsString());
            return;
        }

        ulong steamId = req.SteamId;
        string? reason = req.Reason;
        NetworkDisconnectionReason? disconnectionReason = ToDisconnectionReason(reason);

        // The server has banned the player whether or not they are still here, so the ban is remembered either way
        if (string.Equals(reason, KickReason.BANNED, StringComparison.Ordinal))
        {
            _bannedPlayers.Add(steamId, req.ExpiresAt);
        }

        _game.RunOnGameThread(() =>
        {
            if (!connection.IsActive)
            {
                _logger.LogWarning("Did not kick player {SteamId}: the connection that requested it was lost", steamId);
                return;
            }

            try
            {
                GamePlayer? player = _game.FindPlayer(steamId);
                if (player == null)
                {
                    _logger.LogWarning("Cannot kick player {SteamId}: player is not on the server", steamId);
                    return;
                }

                _game.KickPlayer(player.Slot, disconnectionReason ?? NetworkDisconnectionReason.NETWORK_DISCONNECT_KICKED);
                if (disconnectionReason.HasValue)
                {
                    _logger.LogInformation("Kicked player {SteamId}. Reason: {Reason}", steamId, reason);
                }
                else
                {
                    _logger.LogWarning("Kicked player {SteamId} due to reason: {Reason} (the reason is unknown, you might want to update the agent)", steamId, reason);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to kick player {SteamId}", steamId);
            }
        });
    }

    public void HandleGrantRole(IAgentConnection connection, AgentMessage message)
    {
        GrantRoleRequest? req = message.GetPayloadAsJsonSafe<GrantRoleRequest>();
        if (req == null || req.SteamId == 0)
        {
            _logger.LogWarning("Failed to parse GRANT_ROLE request: {Body}", message.GetPayloadAsString());
            return;
        }

        ulong steamId = req.SteamId;
        string? role = req.Role;
        if (role == null)
        {
            RevokeRole(steamId);
            return;
        }

        if (!_roleManager.IsKnownRole(role))
        {
            _logger.LogWarning("Cannot grant unknown role {Role} to player {SteamId} (you might want to add this role to your agent plugin configuration)", role, steamId);
            // The player keeps no role the server no longer grants them
            RevokeRole(steamId);
            return;
        }

        CultureInfo? language = _config.LanguageSyncEnabled ? ParseLanguage(req.Language, steamId) : null;
        _game.RunOnGameThread(() =>
        {
            // Roles are revoked when the connection is lost, so a grant from that connection must not run afterwards
            if (!connection.IsActive)
            {
                _logger.LogWarning("Did not grant role {Role} to player {SteamId}: the connection that requested it was lost", role, steamId);
                return;
            }

            try
            {
                GamePlayer? player = _game.FindPlayer(steamId);
                if (player == null)
                {
                    _logger.LogWarning("Cannot grant role {Role} to player {SteamId}: player is not on the server", role, steamId);
                    return;
                }

                _roleManager.Grant(steamId, role);
                _logger.LogInformation("Granted role {Role} to player {SteamId}", role, steamId);

                if (language != null)
                {
                    SyncLanguage(player, language);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to grant role {Role} to player {SteamId}", role, steamId);
            }
        });
    }

    /// <summary>
    /// Sets the player's language to the one sent by Rconix, unless they read another language than the server's,
    /// i.e. they have chosen one with css_lang.
    /// </summary>
    private void SyncLanguage(GamePlayer player, CultureInfo language)
    {
        if (!Equals(_game.GetLanguage(player.Slot), _game.GetLanguage(null)))
        {
            _logger.LogDebug("Kept the language of player {SteamId}: they have chosen their own", player.SteamId);
            return;
        }

        _game.SetLanguage(player.SteamId, language);
        _logger.LogDebug("Set the language of player {SteamId} to {Language}", player.SteamId, language.Name);
    }

    /// <summary>
    /// The culture of the language sent by Rconix, or null when none was sent or it is not a language name.
    /// </summary>
    private CultureInfo? ParseLanguage(string? language, ulong steamId)
    {
        if (string.IsNullOrWhiteSpace(language))
        {
            return null;
        }

        try
        {
            return CultureInfo.GetCultureInfo(language.Trim());
        }
        catch (CultureNotFoundException ex)
        {
            _logger.LogExpectedFailure(LogLevel.Warning, ex, "Cannot set unknown language {Language} for player {SteamId}",
                language, steamId);
            return null;
        }
    }

    private void RevokeRole(ulong steamId)
    {
        _game.RunOnGameThread(() =>
        {
            try
            {
                if (_roleManager.Revoke(steamId))
                {
                    _logger.LogInformation("Revoked the role of player {SteamId}", steamId);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to revoke the role of player {SteamId}", steamId);
            }
        });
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
