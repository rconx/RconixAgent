using System.Globalization;
using System.Text;
using CounterStrikeSharp.API.Modules.Admin;
using CounterStrikeSharp.API.Modules.Entities;
using CounterStrikeSharp.API.ValveConstants.Protobuf;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using NSubstitute;
using RconixAgent.Config;
using RconixAgent.Game;
using RconixAgent.Handlers;
using RconixAgent.Protocol;
using RconixAgent.Services;
using RconixAgent.Tests.Support;

namespace RconixAgent.Tests.Handlers;

/// <summary>
/// Requests are validated off the game thread; the game thread only runs while a test runs a world update.
/// </summary>
[Collection(AdminManagerCollection.Name)]
public sealed class PlayerCommandHandlerTests : IDisposable
{
    private const ulong SteamId = 76561198000002001;
    private static readonly SteamID Player = new(SteamId);

    private readonly GameThread _gameThread = new();
    private readonly IGameServer _game;
    private readonly FakeLogger _logger = new();
    private readonly PlayerRoleManager _roleManager = new(new AgentConfig());
    private readonly BannedPlayersCache _bannedPlayers = new(10);
    private readonly TestConnection _connection = new();
    private readonly PlayerCommandHandler _handler;
    private readonly List<string> _gameCallsOffTheGameThread = [];

    public PlayerCommandHandlerTests()
    {
        _game = TestGameServer.Create(_gameThread);
        _game.When(game => game.FindPlayer(Arg.Any<ulong>())).Do(_ => RecordGameCall(nameof(IGameServer.FindPlayer)));
        _game.When(game => game.KickPlayer(Arg.Any<int>(), Arg.Any<NetworkDisconnectionReason>()))
            .Do(_ => RecordGameCall(nameof(IGameServer.KickPlayer)));
        _game.When(game => game.SetLanguage(Arg.Any<ulong>(), Arg.Any<CultureInfo>()))
            .Do(_ => RecordGameCall(nameof(IGameServer.SetLanguage)));
        _handler = new PlayerCommandHandler(_game, new AgentConfig(), _roleManager, _bannedPlayers, _logger);
        // Subscribing to the game events is not a call a request makes
        _game.ClearReceivedCalls();
    }

    [Theory]
    [InlineData("KICKED", NetworkDisconnectionReason.NETWORK_DISCONNECT_KICKED)]
    [InlineData("BANNED", NetworkDisconnectionReason.NETWORK_DISCONNECT_KICKBANADDED)]
    public void PlayerIsKickedOnTheGameThreadWithTheRequestedReason(string reason, NetworkDisconnectionReason disconnectionReason)
    {
        PlayerIsOnTheServer(slot: 7);

        _handler.HandleKickPlayer(_connection, Message(MessageType.KickPlayer, $$"""{"steam_id":{{SteamId}},"reason":"{{reason}}"}"""));
        _game.DidNotReceiveWithAnyArgs().KickPlayer(default, default);
        RunWorldUpdate();

        _game.Received(1).KickPlayer(7, disconnectionReason);
        Assert.Empty(_gameCallsOffTheGameThread);
        _logger.AssertLogged(LogLevel.Information, $"Kicked player {SteamId}. Reason: {reason}");
    }

    [Theory]
    [InlineData("""{"steam_id":76561198000002001,"reason":"TEMP_BAN"}""", "TEMP_BAN")]
    [InlineData("""{"steam_id":76561198000002001}""", "(null)")]
    public void PlayerIsStillKickedForAnUnknownReason(string payload, string reason)
    {
        PlayerIsOnTheServer(slot: 7);

        _handler.HandleKickPlayer(_connection, Message(MessageType.KickPlayer, payload));
        RunWorldUpdate();

        _game.Received(1).KickPlayer(7, NetworkDisconnectionReason.NETWORK_DISCONNECT_KICKED);
        _logger.AssertLogged(LogLevel.Warning, $"Kicked player {SteamId} due to reason: {reason} (the reason is unknown");
    }

    [Fact]
    public void PlayerWhoIsNotOnTheServerIsNotKicked()
    {
        _handler.HandleKickPlayer(_connection, Message(MessageType.KickPlayer, $$"""{"steam_id":{{SteamId}},"reason":"KICKED"}"""));
        RunWorldUpdate();

        _game.DidNotReceiveWithAnyArgs().KickPlayer(default, default);
        Assert.Empty(_gameCallsOffTheGameThread);
        _logger.AssertLogged(LogLevel.Warning, $"Cannot kick player {SteamId}: player is not on the server");
    }

    [Fact]
    public void BanIsRememberedUntilItExpiresEvenIfThePlayerIsNotOnTheServer()
    {
        long expiresAt = DateTimeOffset.UtcNow.AddDays(1).ToUnixTimeMilliseconds();

        _handler.HandleKickPlayer(_connection, Message(MessageType.KickPlayer, $$"""{"steam_id":{{SteamId}},"reason":"BANNED","expires_at":{{expiresAt}}}"""));

        Assert.True(_bannedPlayers.IsBanned(SteamId));
    }

    [Fact]
    public void PermanentBanIsRemembered()
    {
        _handler.HandleKickPlayer(_connection, Message(MessageType.KickPlayer, $$"""{"steam_id":{{SteamId}},"reason":"BANNED","expires_at":null}"""));

        Assert.True(_bannedPlayers.IsBanned(SteamId));
    }

    [Fact]
    public void ExpiredBanIsNotRemembered()
    {
        long expiresAt = DateTimeOffset.UtcNow.AddMinutes(-1).ToUnixTimeMilliseconds();

        _handler.HandleKickPlayer(_connection, Message(MessageType.KickPlayer, $$"""{"steam_id":{{SteamId}},"reason":"BANNED","expires_at":{{expiresAt}}}"""));

        Assert.False(_bannedPlayers.IsBanned(SteamId));
    }

    [Fact]
    public void KickIsNotRememberedAsABan()
    {
        _handler.HandleKickPlayer(_connection, Message(MessageType.KickPlayer, $$"""{"steam_id":{{SteamId}},"reason":"KICKED"}"""));

        Assert.False(_bannedPlayers.IsBanned(SteamId));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("""{"steam_id":0,"reason":"KICKED"}""")]
    [InlineData("""{"steam_id":"76561198000002001"}""")]
    public void KickRequestWithoutAPlayerIsRefusedWithoutTheGameThread(string payload)
    {
        _handler.HandleKickPlayer(_connection, Message(MessageType.KickPlayer, payload));

        Assert.Equal(0, _gameThread.PendingCount);
        Assert.Empty(_game.ReceivedCalls());
        _logger.AssertLogged(LogLevel.Warning, $"Failed to parse KICK_PLAYER request: {payload}");
    }

    [Fact]
    public void RoleIsGrantedOnTheGameThreadToAPlayerOnTheServer()
    {
        PlayerIsOnTheServer(slot: 3);

        _handler.HandleGrantRole(_connection, Message(MessageType.GrantRole, $$"""{"steam_id":{{SteamId}},"role":"MODERATOR"}"""));
        Assert.Null(AdminManager.GetPlayerAdminData(Player));
        RunWorldUpdate();
        Assert.Equal(50U, AdminManager.GetPlayerImmunity(Player));

        Assert.Empty(_gameCallsOffTheGameThread);
        _logger.AssertLogged(LogLevel.Information, $"Granted role MODERATOR to player {SteamId}");
    }

    [Fact]
    public void LanguageSentWithTheRoleIsSetOnTheGameThread()
    {
        PlayerIsOnTheServer(slot: 3);

        _handler.HandleGrantRole(_connection, Message(MessageType.GrantRole, $$"""{"steam_id":{{SteamId}},"role":"MODERATOR","language":"ru"}"""));
        _game.DidNotReceiveWithAnyArgs().SetLanguage(default, default!);
        RunWorldUpdate();

        _game.Received(1).SetLanguage(SteamId, CultureInfo.GetCultureInfo("ru"));
        Assert.Empty(_gameCallsOffTheGameThread);
        _logger.AssertLogged(LogLevel.Debug, $"Set the language of player {SteamId} to ru");
    }

    [Fact]
    public void LanguageIsKeptForAPlayerWhoChoseAnotherLanguageThanTheServer()
    {
        PlayerIsOnTheServer(slot: 3);
        _game.GetLanguage(3).Returns(CultureInfo.GetCultureInfo("de"));

        _handler.HandleGrantRole(_connection, Message(MessageType.GrantRole, $$"""{"steam_id":{{SteamId}},"role":"MODERATOR","language":"ru"}"""));
        RunWorldUpdate();

        Assert.Equal(50U, AdminManager.GetPlayerImmunity(Player));
        _game.DidNotReceiveWithAnyArgs().SetLanguage(default, default!);
    }

    [Fact]
    public void LanguageIsIgnoredWhenLanguageSyncIsDisabled()
    {
        PlayerIsOnTheServer(slot: 3);
        PlayerCommandHandler handler = new(_game, new AgentConfig { LanguageSyncEnabled = false }, _roleManager,
            _bannedPlayers, _logger);

        handler.HandleGrantRole(_connection, Message(MessageType.GrantRole, $$"""{"steam_id":{{SteamId}},"role":"MODERATOR","language":"ru"}"""));
        RunWorldUpdate();

        Assert.Equal(50U, AdminManager.GetPlayerImmunity(Player));
        _game.DidNotReceiveWithAnyArgs().SetLanguage(default, default!);
    }

    [Fact]
    public void UnknownLanguageIsNotSetButTheRoleIsStillGranted()
    {
        PlayerIsOnTheServer(slot: 3);

        _handler.HandleGrantRole(_connection, Message(MessageType.GrantRole, $$"""{"steam_id":{{SteamId}},"role":"MODERATOR","language":"not a language!"}"""));
        _logger.AssertLogged(LogLevel.Warning, $"Cannot set unknown language not a language! for player {SteamId}");
        RunWorldUpdate();

        Assert.Equal(50U, AdminManager.GetPlayerImmunity(Player));
        _game.DidNotReceiveWithAnyArgs().SetLanguage(default, default!);
    }

    [Fact]
    public void RoleIsNotGrantedToAPlayerWhoIsNotOnTheServer()
    {
        _handler.HandleGrantRole(_connection, Message(MessageType.GrantRole, $$"""{"steam_id":{{SteamId}},"role":"MODERATOR"}"""));
        RunWorldUpdate();

        Assert.Null(AdminManager.GetPlayerAdminData(Player));
        Assert.Empty(_gameCallsOffTheGameThread);
        _logger.AssertLogged(LogLevel.Warning, $"Cannot grant role MODERATOR to player {SteamId}: player is not on the server");
    }

    [Fact]
    public void RoleIsHeldForAPlayerWhomSteamHasNotAuthorizedYet()
    {
        PlayerIsNotAuthorizedYet(slot: 3);

        GrantModerator(language: "ru");

        Assert.Null(AdminManager.GetPlayerAdminData(Player));
        _game.DidNotReceiveWithAnyArgs().SetLanguage(default, default!);
        _logger.AssertLogged(LogLevel.Information,
            $"Holding role MODERATOR for player {SteamId} until Steam has verified their SteamID");
    }

    [Fact]
    public void HeldRoleIsGrantedOnTheGameThreadOnceSteamHasAuthorizedThePlayer()
    {
        PlayerIsNotAuthorizedYet(slot: 3);
        GrantModerator(language: "ru");

        PlayerIsOnTheServer(slot: 3);
        RaisePlayerAuthorized(slot: 3, SteamId);
        Assert.Null(AdminManager.GetPlayerAdminData(Player));
        RunWorldUpdate();

        Assert.Equal(50U, AdminManager.GetPlayerImmunity(Player));
        _game.Received(1).SetLanguage(SteamId, CultureInfo.GetCultureInfo("ru"));
        Assert.Empty(_gameCallsOffTheGameThread);
        _logger.AssertLogged(LogLevel.Information, $"Granted role MODERATOR to player {SteamId}");
    }

    [Fact]
    public void RoleIsNotGrantedToAPlayerWhomSteamAuthorizedWithAnotherSteamId()
    {
        const ulong ActualSteamId = SteamId + 1;
        _game.FindPlayer(SteamId).Returns(TestGameServer.Player(slot: 3, SteamId) with { AuthorizedSteamId = ActualSteamId });
        GrantModerator();

        RaisePlayerAuthorized(slot: 3, ActualSteamId);

        Assert.Equal(0, _gameThread.PendingCount);
        Assert.Null(AdminManager.GetPlayerAdminData(Player));
        Assert.Null(AdminManager.GetPlayerAdminData(new SteamID(ActualSteamId)));
    }

    [Fact]
    public void AuthorizedPlayerWithoutAHeldRoleIsLeftAlone()
    {
        RaisePlayerAuthorized(slot: 3, SteamId);

        Assert.Equal(0, _gameThread.PendingCount);
        Assert.Empty(_game.ReceivedCalls());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void HeldRoleIsDroppedWhenThePlayerLeavesBeforeSteamHasAuthorizedThem(bool playerIsStillKnown)
    {
        GamePlayer player = PlayerIsNotAuthorizedYet(slot: 3);
        GrantModerator();

        _game.PlayerDisconnected += Raise.EventWith(new PlayerDisconnectedEventArgs(playerIsStillKnown ? player : null, 3, 2));
        // Someone joins with that SteamID later
        PlayerIsOnTheServer(slot: 3);
        RaisePlayerAuthorized(slot: 3, SteamId);

        Assert.Equal(0, _gameThread.PendingCount);
        Assert.Null(AdminManager.GetPlayerAdminData(Player));
    }

    [Fact]
    public void HeldRoleIsKeptWhenAnotherPlayerLeaves()
    {
        PlayerIsNotAuthorizedYet(slot: 3);
        GrantModerator();

        _game.PlayerDisconnected += Raise.EventWith(new PlayerDisconnectedEventArgs(TestGameServer.Player(slot: 4, SteamId + 1), 4, 2));
        PlayerIsOnTheServer(slot: 3);
        RaisePlayerAuthorized(slot: 3, SteamId);
        RunWorldUpdate();

        Assert.Equal(50U, AdminManager.GetPlayerImmunity(Player));
    }

    [Fact]
    public void HeldRoleIsDroppedWhenItIsRevoked()
    {
        PlayerIsNotAuthorizedYet(slot: 3);
        GrantModerator();

        _handler.HandleGrantRole(_connection, Message(MessageType.GrantRole, $$"""{"steam_id":{{SteamId}},"role":null}"""));
        RunWorldUpdate();
        PlayerIsOnTheServer(slot: 3);
        RaisePlayerAuthorized(slot: 3, SteamId);

        Assert.Equal(0, _gameThread.PendingCount);
        Assert.Null(AdminManager.GetPlayerAdminData(Player));
        _logger.AssertLogged(LogLevel.Information, $"Revoked the role of player {SteamId}");
    }

    [Fact]
    public void HeldRoleIsDroppedWhenTheConnectionThatRequestedItIsLost()
    {
        PlayerIsNotAuthorizedYet(slot: 3);
        GrantModerator();

        _connection.Lose();
        PlayerIsOnTheServer(slot: 3);
        RaisePlayerAuthorized(slot: 3, SteamId);
        RunWorldUpdate();

        Assert.Null(AdminManager.GetPlayerAdminData(Player));
        _logger.AssertLogged(LogLevel.Warning,
            $"Did not grant role MODERATOR to player {SteamId}: the connection that requested it was lost");
    }

    [Fact]
    public void HeldRoleIsReplacedByTheRoleGrantedNext()
    {
        PlayerIsNotAuthorizedYet(slot: 3);
        GrantModerator();
        _handler.HandleGrantRole(_connection, Message(MessageType.GrantRole, $$"""{"steam_id":{{SteamId}},"role":"ADMIN"}"""));
        RunWorldUpdate();

        PlayerIsOnTheServer(slot: 3);
        RaisePlayerAuthorized(slot: 3, SteamId);
        RunWorldUpdate();

        Assert.Equal(75U, AdminManager.GetPlayerImmunity(Player));
    }

    [Theory]
    [InlineData("""{"steam_id":76561198000002001,"role":null}""")]
    [InlineData("""{"steam_id":76561198000002001}""")]
    public void GrantRoleRequestWithoutARoleRevokesTheRoleOnTheGameThreadEvenIfThePlayerHasLeft(string payload)
    {
        _roleManager.Grant(SteamId, "MODERATOR");

        _handler.HandleGrantRole(_connection, Message(MessageType.GrantRole, payload));
        Assert.NotNull(AdminManager.GetPlayerAdminData(Player));
        RunWorldUpdate();
        Assert.Null(AdminManager.GetPlayerAdminData(Player));

        _game.DidNotReceiveWithAnyArgs().FindPlayer(default);
        _logger.AssertLogged(LogLevel.Information, $"Revoked the role of player {SteamId}");
    }

    [Fact]
    public void UnknownRoleIsRefusedBeforeTheGameThreadAndRevokesThePreviousRole()
    {
        _roleManager.Grant(SteamId, "MODERATOR");

        _handler.HandleGrantRole(_connection, Message(MessageType.GrantRole, $$"""{"steam_id":{{SteamId}},"role":"STRANGER"}"""));
        _logger.AssertLogged(LogLevel.Warning, $"Cannot grant unknown role STRANGER to player {SteamId}");
        RunWorldUpdate();

        Assert.Null(AdminManager.GetPlayerAdminData(Player));
        _game.DidNotReceiveWithAnyArgs().FindPlayer(default);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("""{"role":null}""")]
    [InlineData("""{"steam_id":0,"role":"MODERATOR"}""")]
    public void GrantRoleRequestWithoutAPlayerIsRefusedWithoutTheGameThread(string payload)
    {
        _roleManager.Grant(SteamId, "MODERATOR");

        _handler.HandleGrantRole(_connection, Message(MessageType.GrantRole, payload));

        Assert.Equal(0, _gameThread.PendingCount);
        Assert.Equal(50U, AdminManager.GetPlayerImmunity(Player));
        _logger.AssertLogged(LogLevel.Warning, $"Failed to parse GRANT_ROLE request: {payload}");
    }

    [Fact]
    public void FailedGameActionIsLogged()
    {
        _game.FindPlayer(SteamId).Returns(_ => throw new InvalidOperationException("Entity system unavailable"));

        _handler.HandleKickPlayer(_connection, Message(MessageType.KickPlayer, $$"""{"steam_id":{{SteamId}},"reason":"KICKED"}"""));
        RunWorldUpdate();

        _logger.AssertLogged(LogLevel.Error, $"Failed to kick player {SteamId}");
    }

    [Fact]
    public void KickQueuedForALostConnectionIsDropped()
    {
        PlayerIsOnTheServer(slot: 7);

        _handler.HandleKickPlayer(_connection, Message(MessageType.KickPlayer, $$"""{"steam_id":{{SteamId}},"reason":"KICKED"}"""));
        _connection.Lose();
        RunWorldUpdate();

        _game.DidNotReceiveWithAnyArgs().KickPlayer(default, default);
        _logger.AssertLogged(LogLevel.Warning, $"Did not kick player {SteamId}: the connection that requested it was lost");
    }

    [Fact]
    public void GrantQueuedForALostConnectionIsDropped()
    {
        PlayerIsOnTheServer(slot: 3);

        _handler.HandleGrantRole(_connection, Message(MessageType.GrantRole, $$"""{"steam_id":{{SteamId}},"role":"MODERATOR"}"""));
        _connection.Lose();
        RunWorldUpdate();

        Assert.Null(AdminManager.GetPlayerAdminData(Player));
        _logger.AssertLogged(LogLevel.Warning,
            $"Did not grant role MODERATOR to player {SteamId}: the connection that requested it was lost");
    }

    private void PlayerIsOnTheServer(int slot)
    {
        _game.FindPlayer(SteamId).Returns(TestGameServer.Player(slot, SteamId));
        // Configuring the mock calls FindPlayer itself, off the game thread
        _gameCallsOffTheGameThread.Clear();
    }

    /// <summary>
    /// The player is on the server under the SteamID their client reports, which Steam has not authorized yet.
    /// </summary>
    private GamePlayer PlayerIsNotAuthorizedYet(int slot)
    {
        GamePlayer player = TestGameServer.Player(slot, SteamId) with { AuthorizedSteamId = null };
        _game.FindPlayer(SteamId).Returns(player);
        _gameCallsOffTheGameThread.Clear();
        return player;
    }

    /// <summary>
    /// Has Rconix grant the player the MODERATOR role, and runs the grant on the game thread.
    /// </summary>
    private void GrantModerator(string? language = null)
    {
        string languageField = language == null ? "" : $$""","language":"{{language}}" """;
        _handler.HandleGrantRole(_connection,
            Message(MessageType.GrantRole, $$"""{"steam_id":{{SteamId}},"role":"MODERATOR"{{languageField}}}"""));
        RunWorldUpdate();
    }

    private void RaisePlayerAuthorized(int slot, ulong steamId) =>
        _game.PlayerAuthorized += Raise.EventWith(new PlayerAuthorizedEventArgs(slot, steamId));

    private void RecordGameCall(string call)
    {
        if (!_gameThread.IsCurrent)
        {
            _gameCallsOffTheGameThread.Add(call);
        }
    }

    /// <summary>
    /// Runs the one game action the request posted to the game thread.
    /// </summary>
    private void RunWorldUpdate()
    {
        Assert.Equal(1, _gameThread.PendingCount);
        _gameThread.RunWorldUpdate();
        Assert.Equal(0, _gameThread.PendingCount);
    }

    private static AgentMessage Message(MessageType type, string payload) => new(-1, type, Encoding.UTF8.GetBytes(payload));

    public void Dispose()
    {
        _gameThread.Dispose();
        AdminManager.RemovePlayerAdminData(Player);
    }
}
