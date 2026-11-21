using CounterStrikeSharp.API.ValveConstants.Protobuf;
using Microsoft.Extensions.Logging;
using RconixAgent.Game;
using RconixAgent.Protocol;
using RconixAgent.Protocol.Models;
using RconixAgent.Services;
using RconixAgent.Utils;

namespace RconixAgent;

/// <summary>
/// Handles player connect, disconnect and chat (all and team chat) game events, recording stats and forwarding them to
/// the WebSocket server. The events are raised on the main game thread, where the handler only records the change,
/// revokes the role of a disconnecting player and builds the message; sending happens off the game thread.
/// A player whose ban is in the <see cref="BannedPlayersCache"/> is kicked as soon as they connect, and neither their
/// connect nor their disconnect is reported.
/// </summary>
public sealed class PlayerEventHandler
{
    private readonly IGameServer _game;
    private readonly StatsCollector _statsCollector;
    private readonly AgentWebSocketClient _wsClient;
    private readonly PlayerRoleManager _roleManager;
    private readonly BannedPlayersCache _bannedPlayers;
    private readonly ILogger _logger;

    /// <summary>
    /// The slots of the banned players kicked on connect, whose disconnect is not reported. Used on the game thread only.
    /// </summary>
    private readonly HashSet<int> _kickedOnConnect = [];

    public PlayerEventHandler(IGameServer game, StatsCollector statsCollector, AgentWebSocketClient wsClient,
        PlayerRoleManager roleManager, BannedPlayersCache bannedPlayers, ILogger logger)
    {
        _game = game;
        _statsCollector = statsCollector;
        _wsClient = wsClient;
        _roleManager = roleManager;
        _bannedPlayers = bannedPlayers;
        _logger = logger;
    }

    public void Register()
    {
        _game.PlayerConnected += OnPlayerConnected;
        _game.PlayerDisconnected += OnPlayerDisconnected;
        _game.PlayerChatted += OnPlayerChat;
    }

    private void OnPlayerConnected(object? sender, PlayerConnectedEventArgs e)
    {
        GamePlayer player = e.Player;
        _kickedOnConnect.Remove(player.Slot);
        if (!player.IsBot && KickIfBanned(player))
        {
            return;
        }

        long connectedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        _statsCollector.RecordPlayerConnected(player.Slot, connectedAt);

        PlayerConnectedEventPayload eventPayload = new PlayerConnectedEventPayload
        {
            Slot = player.Slot,
            Nickname = player.Name,
            SteamId = PlayerUtils.ResolveSteamId(player),
            IsBot = player.IsBot,
            IpAddress = player.IpAddress,
            Ping = player.Ping,
            Team = PlayerUtils.ResolvePlayerTeam(player),
            Timestamp = connectedAt
        };
        _wsClient.Send(MessageType.PlayerConnect, eventPayload);
    }

    private void OnPlayerDisconnected(object? sender, PlayerDisconnectedEventArgs e)
    {
        GamePlayer? player = e.Player;
        int slot = player?.Slot ?? e.UserId;
        if (_kickedOnConnect.Remove(slot))
        {
            return;
        }

        _statsCollector.RecordPlayerDisconnected(slot);
        if (player != null && !player.IsBot && _roleManager.Revoke(player.SteamId))
        {
            _logger.LogInformation("Revoked the role of disconnected player {SteamId}", player.SteamId);
        }

        PlayerDisconnectedEventPayload eventPayload = new PlayerDisconnectedEventPayload
        {
            Slot = slot,
            Reason = e.Reason,
            Timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
        };
        _wsClient.Send(MessageType.PlayerDisconnect, eventPayload);
    }

    /// <summary>
    /// Kicks the player if the cache holds a ban of theirs that has not expired yet.
    /// </summary>
    /// <returns>Whether the player was kicked.</returns>
    private bool KickIfBanned(GamePlayer player)
    {
        ulong steamId = PlayerUtils.ResolveSteamId(player);
        if (!_bannedPlayers.IsBanned(steamId))
        {
            return false;
        }

        try
        {
            _game.KickPlayer(player.Slot, NetworkDisconnectionReason.NETWORK_DISCONNECT_KICKBANADDED);
        }
        catch (Exception ex)
        {
            // Rconix still learns of the player, and kicks them again
            _logger.LogError(ex, "Failed to kick banned player {SteamId} on connect", steamId);
            return false;
        }

        _kickedOnConnect.Add(player.Slot);
        _logger.LogInformation("Kicked banned player {SteamId} on connect", steamId);
        return true;
    }

    private void OnPlayerChat(object? sender, PlayerChatEventArgs e)
    {
        GamePlayer? player = e.Player;
        string message = e.Message;
        if (player == null || player.IsBot || string.IsNullOrWhiteSpace(message))
        {
            return;
        }

        PlayerChatMessagePayload payload = new PlayerChatMessagePayload
        {
            SteamId = PlayerUtils.ResolveSteamId(player),
            Nickname = player.Name,
            Team = PlayerUtils.ResolvePlayerTeam(player),
            ChatType = e.IsTeamOnly ? PlayerChatType.TEAM : PlayerChatType.ALL,
            Message = message,
            Timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
        };
        _wsClient.Send(MessageType.PlayerChat, payload);
    }
}
