using CounterStrikeSharp.API.Modules.Admin;
using CounterStrikeSharp.API.Modules.Entities;
using CounterStrikeSharp.API.Modules.Utils;
using CounterStrikeSharp.API.ValveConstants.Protobuf;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Testing;
using NSubstitute;
using RconixAgent.Config;
using RconixAgent.Game;
using RconixAgent.Protocol;
using RconixAgent.Protocol.Models;
using RconixAgent.Services;
using RconixAgent.Tests.Support;

namespace RconixAgent.Tests.GameEvents;

[Collection(AdminManagerCollection.Name)]
public sealed class PlayerEventHandlerTests : IAsyncLifetime, IDisposable
{
    private const ulong SteamId = 76561198000004001;
    private static readonly SteamID Player = new(SteamId);

    private readonly GameThread _gameThread = new();
    private readonly IGameServer _game;
    private readonly PlayerRoleManager _roleManager = new(new AgentConfig());
    private readonly BannedPlayersCache _bannedPlayers = new(10);
    private readonly FakeLogger _logger = new();
    private readonly StatsCollector _statsCollector;
    private RegisteredClient _agent = null!;

    public PlayerEventHandlerTests()
    {
        _game = TestGameServer.Create(_gameThread);
        _statsCollector = new StatsCollector(_game, new AgentConfig(), "1.0.0", NullLogger.Instance);
    }

    public async Task InitializeAsync()
    {
        _agent = await RegisteredClient.StartAsync();
        new PlayerEventHandler(_game, _statsCollector, _agent.Client, _roleManager, _bannedPlayers, _logger).Register();
    }

    [Fact]
    public async Task ConnectedPlayerIsReportedToTheServer()
    {
        long before = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        _game.PlayerConnected += Raise.EventWith(new PlayerConnectedEventArgs(TestGameServer.Player(slot: 3, steamId: SteamId)));

        PlayerConnectedEventPayload? payload =
            (await _agent.Connection.ReceiveAsync(MessageType.PlayerConnect)).GetPayloadAsJson<PlayerConnectedEventPayload>();
        Assert.NotNull(payload);
        Assert.Equal(3, payload.Slot);
        Assert.Equal("PlayerOne", payload.Nickname);
        Assert.Equal(SteamId, payload.SteamId);
        Assert.False(payload.IsBot);
        Assert.Equal("198.51.100.7:27005", payload.IpAddress);
        Assert.Equal(25U, payload.Ping);
        Assert.Equal(PlayerTeam.CT, payload.Team);
        Assert.InRange(payload.Timestamp, before, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    }

    [Fact]
    public async Task ConnectedBotIsReportedWithoutASteamId()
    {
        _game.PlayerConnected += Raise.EventWith(new PlayerConnectedEventArgs(TestGameServer.Bot(slot: 5)));

        PlayerConnectedEventPayload? payload =
            (await _agent.Connection.ReceiveAsync(MessageType.PlayerConnect)).GetPayloadAsJson<PlayerConnectedEventPayload>();
        Assert.NotNull(payload);
        Assert.Equal(0UL, payload.SteamId);
        Assert.True(payload.IsBot);
        Assert.Equal(PlayerTeam.T, payload.Team);
    }

    [Fact]
    public async Task ConnectionTimeIsReportedForThePlayerUntilTheyDisconnect()
    {
        GamePlayer player = TestGameServer.Player(slot: 3, steamId: SteamId);
        _game.GetPlayers().Returns([player]);

        _game.PlayerConnected += Raise.EventWith(new PlayerConnectedEventArgs(player));
        long connectedAt = (await _agent.Connection.ReceiveAsync(MessageType.PlayerConnect))
            .GetPayloadAsJson<PlayerConnectedEventPayload>()!.Timestamp;
        ReportPayload whileConnected = await _gameThread.RunUntilAsync(_statsCollector.GetReportPayload());

        _game.PlayerDisconnected += Raise.EventWith(new PlayerDisconnectedEventArgs(player, 3, 2));
        ReportPayload afterDisconnect = await _gameThread.RunUntilAsync(_statsCollector.GetReportPayload());

        Assert.Equal(connectedAt, Assert.Single(whileConnected.Players).ConnectedAt);
        Assert.Equal(0, Assert.Single(afterDisconnect.Players).ConnectedAt);
    }

    [Fact]
    public async Task DisconnectedPlayerIsReportedToTheServerAndLosesTheirRole()
    {
        _roleManager.Grant(SteamId, "MODERATOR");
        long before = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        _game.PlayerDisconnected += Raise.EventWith(
            new PlayerDisconnectedEventArgs(TestGameServer.Player(slot: 3, steamId: SteamId), 3, 55));

        PlayerDisconnectedEventPayload? payload =
            (await _agent.Connection.ReceiveAsync(MessageType.PlayerDisconnect)).GetPayloadAsJson<PlayerDisconnectedEventPayload>();
        Assert.NotNull(payload);
        Assert.Equal(3, payload.Slot);
        Assert.Equal(55, payload.Reason);
        Assert.InRange(payload.Timestamp, before, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        Assert.Null(AdminManager.GetPlayerAdminData(Player));
        _logger.AssertLogged(LogLevel.Information, $"Revoked the role of disconnected player {SteamId}");
    }

    [Fact]
    public async Task DisconnectOfAPlayerNoLongerKnownIsReportedForTheirUserId()
    {
        _game.PlayerDisconnected += Raise.EventWith(new PlayerDisconnectedEventArgs(null, 9, 2));

        PlayerDisconnectedEventPayload? payload =
            (await _agent.Connection.ReceiveAsync(MessageType.PlayerDisconnect)).GetPayloadAsJson<PlayerDisconnectedEventPayload>();
        Assert.Equal(9, payload?.Slot);
    }

    [Fact]
    public async Task DisconnectedBotDoesNotRevokeTheRoleOfAPlayerWithTheSameSteamId()
    {
        _roleManager.Grant(SteamId, "MODERATOR");

        _game.PlayerDisconnected += Raise.EventWith(
            new PlayerDisconnectedEventArgs(TestGameServer.Bot() with { SteamId = SteamId, Team = CsTeam.Spectator }, 5, 2));

        await _agent.Connection.ReceiveAsync(MessageType.PlayerDisconnect);
        Assert.NotNull(AdminManager.GetPlayerAdminData(Player));
        Assert.Equal(0, _logger.Collector.Count);
    }

    [Fact]
    public async Task BannedPlayerIsKickedOnConnectWithoutReportingTheirConnectOrDisconnect()
    {
        _bannedPlayers.Add(SteamId, DateTimeOffset.UtcNow.AddDays(1).ToUnixTimeMilliseconds());
        GamePlayer player = TestGameServer.Player(slot: 3, steamId: SteamId);

        _game.PlayerConnected += Raise.EventWith(new PlayerConnectedEventArgs(player));
        _game.PlayerDisconnected += Raise.EventWith(new PlayerDisconnectedEventArgs(player, 3, 41));

        _game.Received(1).KickPlayer(3, NetworkDisconnectionReason.NETWORK_DISCONNECT_KICKBANADDED);
        await _agent.AssertNothingSentAsync();
        _logger.AssertLogged(LogLevel.Information, $"Kicked banned player {SteamId} on connect");
    }

    [Fact]
    public async Task PlayerWhoseBanHasExpiredIsReported()
    {
        _bannedPlayers.Add(SteamId, DateTimeOffset.UtcNow.AddMilliseconds(50).ToUnixTimeMilliseconds());
        await Task.Delay(100);

        _game.PlayerConnected += Raise.EventWith(new PlayerConnectedEventArgs(TestGameServer.Player(slot: 3, steamId: SteamId)));

        await _agent.Connection.ReceiveAsync(MessageType.PlayerConnect);
        _game.DidNotReceiveWithAnyArgs().KickPlayer(default, default);
    }

    [Fact]
    public async Task NextPlayerInTheSlotOfAKickedBannedPlayerIsReported()
    {
        _bannedPlayers.Add(SteamId, expiresAt: null);
        _game.PlayerConnected += Raise.EventWith(new PlayerConnectedEventArgs(TestGameServer.Player(slot: 3, steamId: SteamId)));

        // The disconnect of the banned player was missed; the next player in the slot is reported as usual
        GamePlayer next = TestGameServer.Player(slot: 3, steamId: SteamId + 1);
        _game.PlayerConnected += Raise.EventWith(new PlayerConnectedEventArgs(next));
        _game.PlayerDisconnected += Raise.EventWith(new PlayerDisconnectedEventArgs(next, 3, 2));

        await _agent.Connection.ReceiveAsync(MessageType.PlayerConnect);
        await _agent.Connection.ReceiveAsync(MessageType.PlayerDisconnect);
    }

    [Theory]
    [InlineData(false, PlayerChatType.ALL)]
    [InlineData(true, PlayerChatType.TEAM)]
    public async Task ChatMessageIsForwardedToTheServer(bool isTeamOnly, string chatType)
    {
        long before = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        Chat(TestGameServer.Player() with { Team = CsTeam.Terrorist }, "gg wp", isTeamOnly);

        PlayerChatMessagePayload? payload =
            (await _agent.Connection.ReceiveAsync(MessageType.PlayerChat)).GetPayloadAsJson<PlayerChatMessagePayload>();
        Assert.NotNull(payload);
        Assert.Equal(TestGameServer.SteamId, payload.SteamId);
        Assert.Equal("PlayerOne", payload.Nickname);
        Assert.Equal(PlayerTeam.T, payload.Team);
        Assert.Equal(chatType, payload.ChatType);
        Assert.Equal("gg wp", payload.Message);
        Assert.InRange(payload.Timestamp, before, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task BlankChatMessageIsNotForwarded(string message)
    {
        Chat(TestGameServer.Player(), message, isTeamOnly: false);

        await _agent.AssertNothingSentAsync();
    }

    [Fact]
    public async Task BotChatMessageIsNotForwarded()
    {
        Chat(TestGameServer.Bot(), "gg", isTeamOnly: false);

        await _agent.AssertNothingSentAsync();
    }

    [Fact]
    public async Task ChatMessageOfAnUnknownPlayerIsNotForwarded()
    {
        Chat(null, "gg", isTeamOnly: false);

        await _agent.AssertNothingSentAsync();
    }

    private void Chat(GamePlayer? player, string message, bool isTeamOnly) =>
        _game.PlayerChatted += Raise.EventWith(new PlayerChatEventArgs(player, message, isTeamOnly));

    public Task DisposeAsync() => Task.CompletedTask;

    public void Dispose()
    {
        _agent.Dispose();
        _gameThread.Dispose();
        AdminManager.RemovePlayerAdminData(Player);
    }
}
