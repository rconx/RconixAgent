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
/// </summary>
public sealed class PlayerEventHandler
{
    private readonly IGameServer _game;
    private readonly StatsCollector _statsCollector;
    private readonly AgentWebSocketClient _wsClient;
    private readonly PlayerRoleManager _roleManager;
    private readonly ILogger _logger;

    public PlayerEventHandler(IGameServer game, StatsCollector statsCollector, AgentWebSocketClient wsClient,
        PlayerRoleManager roleManager, ILogger logger)
    {
        _game = game;
        _statsCollector = statsCollector;
        _wsClient = wsClient;
        _roleManager = roleManager;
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
