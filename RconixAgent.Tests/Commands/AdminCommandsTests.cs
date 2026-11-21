using System.Globalization;
using CounterStrikeSharp.API.Modules.Utils;
using CounterStrikeSharp.API.ValveConstants.Protobuf;
using Microsoft.Extensions.Logging.Testing;
using NSubstitute;
using RconixAgent.Commands;
using RconixAgent.Game;
using RconixAgent.Localization;
using RconixAgent.Protocol;
using RconixAgent.Protocol.Models;
using RconixAgent.Services;
using RconixAgent.Tests.Support;

namespace RconixAgent.Tests.Commands;

/// <summary>
/// The kick and ban commands together with the moderation service: the agent server is asked first, and the player
/// is kicked only once it has answered with success.
/// </summary>
public sealed class AdminCommandsTests : IDisposable
{
    private const ulong AdminSteamId = 76561198000003001;
    private const ulong TargetSteamId = 76561198000003002;
    private const ulong OtherSteamId = 76561198000003003;
    private const ulong ShortNameSteamId = 76561198000003004;
    private const ulong AbsentSteamId = 76561198000003099;

    private readonly GameThread _gameThread = new();
    private readonly IGameServer _game;
    private readonly FakeRequestSender _requests = new();
    private readonly BannedPlayersCache _bannedPlayers = new(10);
    private readonly PlayerModerationService _moderation;
    private readonly AdminCommands _commands;
    private readonly List<string> _replies = [];
    private readonly List<GamePlayer> _players = [];

    public AdminCommandsTests()
    {
        _game = TestGameServer.Create(_gameThread);
        _game.GetPlayers().Returns(_ => _players.ToList());
        _game.FindPlayer(Arg.Any<ulong>()).Returns(call => _players.Find(p => p.SteamId == call.Arg<ulong>()));
        _game.HasPermission(AdminSteamId, Arg.Any<string>()).Returns(true);
        _game.CanTarget(Arg.Any<ulong>(), Arg.Any<ulong>()).Returns(true);
        _moderation = new PlayerModerationService(_game, _requests, _bannedPlayers, new FakeLogger());
        _commands = new AdminCommands(_game, _moderation);
        _gameThread.StartWorldUpdates();
    }

    private static readonly CultureInfo Russian = CultureInfo.GetCultureInfo("ru-RU");

    private GamePlayer Admin => _players.Single(p => p.SteamId == AdminSteamId);

    [Fact]
    public void RegistersTheKickAndBanCommands()
    {
        _commands.Register();

        _game.Received(1).RegisterCommand("css_kick", Arg.Any<string>(), Arg.Any<Action<GameCommand>>());
        _game.Received(1).RegisterCommand("css_ban", Arg.Any<string>(), Arg.Any<Action<GameCommand>>());
    }

    [Fact]
    public async Task KickIsSentAndThePlayerIsKickedOnceApproved()
    {
        AddPlayers();
        _requests.Respond(new AdminKickPlayerResponse { Success = true });

        await _commands.OnKick(Command(Admin, "targetp"));

        (MessageType type, object payload) = Assert.Single(_requests.Sent);
        Assert.Equal(MessageType.AdminKickPlayer, type);
        AdminKickPlayerRequest request = Assert.IsType<AdminKickPlayerRequest>(payload);
        Assert.Equal(AdminSteamId, request.ActorSteamId);
        Assert.Equal("AdminPlayer", request.ActorNickname);
        Assert.Equal(TargetSteamId, request.SteamId);
        Assert.Equal("TargetPlayer", request.Nickname);
        _game.Received(1).KickPlayer(4, NetworkDisconnectionReason.NETWORK_DISCONNECT_KICKED);
        await WaitForChatAsync(1, $"Kicked TargetPlayer ({TargetSteamId}).");
    }

    [Fact]
    public void RepliesAreInTheLanguageTheCallerChoseInCounterStrikeSharp()
    {
        AddPlayers();
        _game.GetLanguage(1).Returns(Russian);

        _ = _commands.OnKick(Command(Admin, ""));
        _ = _commands.OnBan(Command(Admin, "TargetPlayer 10x"));

        Assert.Contains("[Rconix] Использование: css_kick <ник|steamid>", _replies);
        Assert.Contains(_replies, r => r.StartsWith("[Rconix] Неверный срок «10x». Использование: css_ban <ник|steamid>",
            StringComparison.Ordinal));
    }

    [Fact]
    public void EachCallerReadsTheirOwnLanguage()
    {
        AddPlayers();
        _game.GetLanguage(1).Returns(Russian);
        GamePlayer target = _players.Single(p => p.SteamId == TargetSteamId);

        _ = _commands.OnKick(Command(Admin, ""));
        _ = _commands.OnKick(Command(target, "AdminPlayer"));

        Assert.Equal(
            ["[Rconix] Использование: css_kick <ник|steamid>", "[Rconix] You do not have permission to use this command."],
            _replies);
    }

    [Fact]
    public async Task OutcomeOfAKickIsToldInTheLanguageOfTheAdmin()
    {
        AddPlayers();
        _game.GetLanguage(1).Returns(Russian);
        _requests.Respond(new AdminKickPlayerResponse { Success = true });

        await _commands.OnKick(Command(Admin, "TargetPlayer"));

        await WaitForChatAsync(1, $"[Rconix] Игрок TargetPlayer ({TargetSteamId}) кикнут.");
    }

    [Fact]
    public async Task OutcomeOfABanIsToldInTheLanguageOfTheAdmin()
    {
        AddPlayers();
        _game.GetLanguage(1).Returns(Russian);
        _requests.Respond(new AdminBanPlayerResponse { Success = true });

        await _commands.OnBan(Command(Admin, "TargetPlayer 1d6h"));

        await WaitForChatAsync(1, $"[Rconix] Игрок TargetPlayer ({TargetSteamId}) забанен на 1д 6ч.");
    }

    [Fact]
    public async Task RefusalIsToldInTheLanguageOfTheAdmin()
    {
        AddPlayers();
        _game.GetLanguage(1).Returns(Russian);
        _requests.Respond(new AdminBanPlayerResponse { Success = false, Error = BanPlayerError.AlreadyBanned });

        await _commands.OnBan(Command(Admin, "TargetPlayer permanent"));

        await WaitForChatAsync(1, $"Не удалось забанить TargetPlayer ({TargetSteamId}): игрок уже забанен.");
    }

    [Fact]
    public async Task ServerConsoleReadsTheServerLanguage()
    {
        AddPlayers();
        _game.GetLanguage(null).Returns(Russian);
        _requests.Respond(new AdminKickPlayerResponse { Success = true });

        await _commands.OnKick(Command(null, TargetSteamId.ToString(CultureInfo.InvariantCulture)));

        await TestExtensions.WaitUntilAsync(() =>
            _game.ReceivedCalls().Any(c => c.GetMethodInfo().Name == nameof(IGameServer.PrintToServerConsole)));
        _game.Received(1).PrintToServerConsole(Arg.Is<string>(m => Plain(m) == $"[Rconix] Игрок TargetPlayer ({TargetSteamId}) кикнут."));
    }

    [Fact]
    public async Task RefusedKickDoesNotKickThePlayer()
    {
        AddPlayers();
        _requests.Respond(new AdminKickPlayerResponse { Success = false });

        await _commands.OnKick(Command(Admin, "TargetPlayer"));

        _game.DidNotReceiveWithAnyArgs().KickPlayer(default, default);
        await WaitForChatAsync(1, $"Could not kick TargetPlayer ({TargetSteamId}): Rconix refused the kick.");
    }

    [Fact]
    public async Task ResponseOfAnotherTypeIsInvalidAndDoesNotKick()
    {
        AddPlayers();
        _requests.Respond(new AdminKickPlayerResponse { Success = true }, type: MessageType.AdminBanPlayer);

        await _commands.OnKick(Command(Admin, "TargetPlayer"));

        _game.DidNotReceiveWithAnyArgs().KickPlayer(default, default);
        await WaitForChatAsync(1, $"Could not kick TargetPlayer ({TargetSteamId}): Rconix sent an invalid response.");
    }

    [Fact]
    public async Task BanResponseOfAnotherTypeIsInvalidAndDoesNotKick()
    {
        AddPlayers();
        _requests.Respond(new AdminBanPlayerResponse { Success = true }, type: MessageType.AdminKickPlayer);

        await _commands.OnBan(Command(Admin, "TargetPlayer 1h"));

        _game.DidNotReceiveWithAnyArgs().KickPlayer(default, default);
        await WaitForChatAsync(1, $"Could not ban TargetPlayer ({TargetSteamId}): Rconix sent an invalid response.");
    }

    [Fact]
    public async Task KickFailsWhenTheAgentIsNotConnected()
    {
        AddPlayers();
        _requests.Fail(new AgentNotConnectedException());

        await _commands.OnKick(Command(Admin, "TargetPlayer"));

        _game.DidNotReceiveWithAnyArgs().KickPlayer(default, default);
        await WaitForChatAsync(1, "the server is not connected to Rconix");
    }

    [Fact]
    public async Task KickFailsWhenTheServerDoesNotRespond()
    {
        AddPlayers();
        _requests.Fail(new TimeoutException());

        await _commands.OnKick(Command(Admin, "TargetPlayer"));

        _game.DidNotReceiveWithAnyArgs().KickPlayer(default, default);
        await WaitForChatAsync(1, "Rconix did not respond");
    }

    [Fact]
    public async Task KickFromTheServerConsoleIsReportedAsActorZero()
    {
        AddPlayers();
        _requests.Respond(new AdminKickPlayerResponse { Success = true });

        await _commands.OnKick(Command(null, TargetSteamId.ToString(System.Globalization.CultureInfo.InvariantCulture)));

        AdminKickPlayerRequest request = Assert.IsType<AdminKickPlayerRequest>(Assert.Single(_requests.Sent).Payload);
        Assert.Equal(0UL, request.ActorSteamId);
        Assert.Null(request.ActorNickname);
        _game.Received(1).KickPlayer(4, NetworkDisconnectionReason.NETWORK_DISCONNECT_KICKED);
        await TestExtensions.WaitUntilAsync(() =>
            _game.ReceivedCalls().Any(c => c.GetMethodInfo().Name == nameof(IGameServer.PrintToServerConsole)));
        _game.Received(1).PrintToServerConsole(Arg.Is<string>(m => Plain(m) == $"[Rconix] Kicked TargetPlayer ({TargetSteamId})."));
    }

    [Fact]
    public async Task PlayerWhoLeftBeforeTheApprovalIsNotKicked()
    {
        AddPlayers();
        _requests.Respond(new AdminKickPlayerResponse { Success = true }, beforeResponding: () =>
            _players.RemoveAll(p => p.SteamId == TargetSteamId));

        await _commands.OnKick(Command(Admin, "TargetPlayer"));

        _game.DidNotReceiveWithAnyArgs().KickPlayer(default, default);
        await WaitForChatAsync(1, $"TargetPlayer ({TargetSteamId}) left the server before they could be kicked.");
    }

    [Fact]
    public async Task BanIsSentAndThePlayerIsKickedWithTheBanReasonOnceApproved()
    {
        AddPlayers();
        _requests.Respond(new AdminBanPlayerResponse { Success = true, ExpiresAt = 1792300000000 });

        await _commands.OnBan(Command(Admin, "TargetPlayer 1d6h Wall hacking"));

        AdminBanPlayerRequest request = Assert.IsType<AdminBanPlayerRequest>(Assert.Single(_requests.Sent).Payload);
        Assert.Equal(MessageType.AdminBanPlayer, _requests.Sent[0].Type);
        Assert.Equal(AdminSteamId, request.ActorSteamId);
        Assert.Equal("AdminPlayer", request.ActorNickname);
        Assert.Equal(TargetSteamId, request.SteamId);
        Assert.Equal(30 * 3600, request.DurationSeconds);
        Assert.Equal("Wall hacking", request.Reason);
        _game.Received(1).KickPlayer(4, NetworkDisconnectionReason.NETWORK_DISCONNECT_KICKBANADDED);
        await WaitForChatAsync(1, $"Banned TargetPlayer ({TargetSteamId}) for 1d 6h.");
    }

    [Fact]
    public async Task ApprovedBanIsRememberedUntilItExpires()
    {
        AddPlayers();
        long expiresAt = DateTimeOffset.UtcNow.AddDays(1).ToUnixTimeMilliseconds();
        _requests.Respond(new AdminBanPlayerResponse { Success = true, ExpiresAt = expiresAt });

        await _commands.OnBan(Command(Admin, "TargetPlayer 1d"));

        Assert.True(_bannedPlayers.IsBanned(TargetSteamId));
    }

    [Fact]
    public async Task RefusedBanIsNotRemembered()
    {
        AddPlayers();
        _requests.Respond(new AdminBanPlayerResponse { Success = false, Error = BanPlayerError.AlreadyBanned });

        await _commands.OnBan(Command(Admin, "TargetPlayer 1h"));

        Assert.False(_bannedPlayers.IsBanned(TargetSteamId));
    }

    [Fact]
    public async Task PermanentBanWithoutAReason()
    {
        AddPlayers();
        _requests.Respond(new AdminBanPlayerResponse { Success = true });

        await _commands.OnBan(Command(Admin, "\"TargetPlayer\" permanent"));

        AdminBanPlayerRequest request = Assert.IsType<AdminBanPlayerRequest>(Assert.Single(_requests.Sent).Payload);
        Assert.Equal(0, request.DurationSeconds);
        Assert.Null(request.Reason);
        await WaitForChatAsync(1, $"Banned TargetPlayer ({TargetSteamId}) permanently.");
        Assert.True(_bannedPlayers.IsBanned(TargetSteamId));
    }

    [Theory]
    [InlineData(BanPlayerError.AlreadyBanned, "they are already banned.")]
    [InlineData(BanPlayerError.ReasonTooLong, "the reason is too long.")]
    [InlineData(BanPlayerError.InvalidDuration, "the duration is invalid.")]
    [InlineData(BanPlayerError.Error, "Rconix failed to ban them.")]
    [InlineData("SOMETHING_NEW", "Rconix failed to ban them.")]
    public async Task RefusedBanDoesNotKickThePlayerAndTellsWhy(string error, string message)
    {
        AddPlayers();
        _requests.Respond(new AdminBanPlayerResponse { Success = false, Error = error });

        await _commands.OnBan(Command(Admin, "TargetPlayer 1h"));

        _game.DidNotReceiveWithAnyArgs().KickPlayer(default, default);
        await WaitForChatAsync(1, $"Could not ban TargetPlayer ({TargetSteamId}): " + message);
    }

    [Fact]
    public void ReasonLongerThan128Utf8BytesIsRejectedWithoutAsking()
    {
        AddPlayers();

        // 65 two-byte characters: 65 characters, but 130 bytes
        _ = _commands.OnBan(Command(Admin, "TargetPlayer 1h " + new string('é', 65)));

        Assert.Empty(_requests.Sent);
        Assert.Contains(_replies, r => r.Contains("The reason is too long", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ReasonOfExactly128Utf8BytesIsAccepted()
    {
        AddPlayers();
        _requests.Respond(new AdminBanPlayerResponse { Success = true });

        await _commands.OnBan(Command(Admin, "TargetPlayer 1h   " + new string('é', 64) + "  "));

        Assert.Equal(new string('é', 64), Assert.IsType<AdminBanPlayerRequest>(Assert.Single(_requests.Sent).Payload).Reason);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("TargetPlayer")]
    public void BanWithoutATargetAndADurationShowsTheUsage(string args)
    {
        AddPlayers();

        _ = _commands.OnBan(Command(Admin, args));

        Assert.Empty(_requests.Sent);
        Assert.Contains(_replies, r => r.StartsWith("[Rconix] Usage: css_ban <nickname|steamid> <duration|permanent> [reason]",
            StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("10")]
    [InlineData("0m")]
    [InlineData("1x")]
    [InlineData("d1")]
    [InlineData("forever")]
    public void BanWithAnInvalidDurationIsRejected(string duration)
    {
        AddPlayers();

        _ = _commands.OnBan(Command(Admin, "TargetPlayer " + duration));

        Assert.Empty(_requests.Sent);
        Assert.Contains(_replies, r => r.Contains($"Invalid duration \"{duration}\"", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\"\"")]
    public void KickWithoutATargetShowsTheUsage(string args)
    {
        AddPlayers();

        _ = _commands.OnKick(Command(Admin, args));

        Assert.Empty(_requests.Sent);
        Assert.Contains("[Rconix] Usage: css_kick <nickname|steamid>", _replies);
    }

    [Fact]
    public void ChatCommandsWithoutArgumentsAreAnsweredWithTheChatUsage()
    {
        AddPlayers();

        _ = _commands.OnKick(new GameCommand(Admin, "", Record, IsChat: true));
        _ = _commands.OnBan(new GameCommand(Admin, "", Record, IsChat: true));

        Assert.Equal(
            ["[Rconix] Usage: !kick <nickname|steamid>",
             "[Rconix] Usage: !ban <nickname|steamid> <duration|permanent> [reason]. Duration: e.g. 30m, 12h, 7d, 2w, 1mo or 1d6h"],
            _replies);
    }

    [Fact]
    public void RepliesAreColored()
    {
        AddPlayers();
        List<string> replies = [];

        _ = _commands.OnKick(new GameCommand(Admin, "nobody", replies.Add, IsChat: true));

        Assert.Equal(
            $" {ChatColors.LightBlue}[Rconix]{ChatColors.Default} {ChatColors.LightRed}No player matches \"{ChatColors.Gold}nobody{ChatColors.LightRed}\".",
            Assert.Single(replies));
    }

    [Fact]
    public void PlayerWithoutThePermissionCannotKickOrBan()
    {
        AddPlayers();
        _game.HasPermission(AdminSteamId, PlayerModerationService.KickPermission).Returns(false);
        _game.HasPermission(AdminSteamId, PlayerModerationService.BanPermission).Returns(false);

        _ = _commands.OnKick(Command(Admin, "TargetPlayer"));
        _ = _commands.OnBan(Command(Admin, "TargetPlayer 1h"));

        Assert.Empty(_requests.Sent);
        Assert.Equal(2, _replies.Count(r => r.Contains("You do not have permission", StringComparison.Ordinal)));
    }

    [Fact]
    public void PlayerWhoseSteamIdIsNotAuthorizedCannotKick()
    {
        AddPlayers();
        GamePlayer unverified = Admin with { AuthorizedSteamId = null };

        _ = _commands.OnKick(Command(unverified, "TargetPlayer"));

        Assert.Empty(_requests.Sent);
        Assert.Contains(_replies, r => r.Contains("has not been verified", StringComparison.Ordinal));
    }

    [Fact]
    public void PlayerWithHigherImmunityCannotBeTargeted()
    {
        AddPlayers();
        _game.CanTarget(AdminSteamId, TargetSteamId).Returns(false);

        _ = _commands.OnKick(Command(Admin, "TargetPlayer"));

        Assert.Empty(_requests.Sent);
        Assert.Contains(_replies, r => r.Contains($"You cannot kick TargetPlayer ({TargetSteamId}): their immunity is higher than yours", StringComparison.Ordinal));
    }

    [Fact]
    public void AdminCannotKickThemselves()
    {
        AddPlayers();

        _ = _commands.OnKick(Command(Admin, "AdminPlayer"));

        Assert.Empty(_requests.Sent);
        Assert.Contains(_replies, r => r.Contains("You cannot kick yourself", StringComparison.Ordinal));
    }

    [Fact]
    public void AmbiguousNicknameListsTheMatchingPlayers()
    {
        AddPlayers();

        _ = _commands.OnKick(Command(Admin, "player"));

        Assert.Empty(_requests.Sent);
        Assert.Contains(_replies, r => r.Contains($"Several players match \"player\": AdminPlayer ({AdminSteamId}), TargetPlayer ({TargetSteamId}), Target Player Two ({OtherSteamId})",
            StringComparison.Ordinal));
    }

    [Fact]
    public async Task ExactNicknameWinsOverPartialMatches()
    {
        AddPlayers();
        _requests.Respond(new AdminKickPlayerResponse { Success = true });

        await _commands.OnKick(Command(Admin, "targetplayer"));

        Assert.Equal(TargetSteamId, Assert.IsType<AdminKickPlayerRequest>(Assert.Single(_requests.Sent).Payload).SteamId);
    }

    [Fact]
    public async Task NicknameWithSpacesNeedsNoQuotesForKick()
    {
        AddPlayers();
        _requests.Respond(new AdminKickPlayerResponse { Success = true });

        await _commands.OnKick(Command(Admin, "Target Player Two"));

        Assert.Equal(OtherSteamId, Assert.IsType<AdminKickPlayerRequest>(Assert.Single(_requests.Sent).Payload).SteamId);
    }

    [Fact]
    public async Task QuotedNicknameWithSpacesCanBeBanned()
    {
        AddPlayers();
        _requests.Respond(new AdminBanPlayerResponse { Success = true });

        await _commands.OnBan(Command(Admin, "\"Target Player Two\" 2w Toxic"));

        AdminBanPlayerRequest request = Assert.IsType<AdminBanPlayerRequest>(Assert.Single(_requests.Sent).Payload);
        Assert.Equal(OtherSteamId, request.SteamId);
        Assert.Equal(14 * 86400, request.DurationSeconds);
        Assert.Equal("Toxic", request.Reason);
    }

    [Fact]
    public void UnknownPlayerAndBotsAreNotFound()
    {
        AddPlayers();
        _players.Add(TestGameServer.Bot(slot: 9));

        _ = _commands.OnKick(Command(Admin, "nobody"));
        _ = _commands.OnKick(Command(Admin, "Albert"));

        Assert.Empty(_requests.Sent);
        Assert.Contains(_replies, r => r.Contains("No player matches \"nobody\"", StringComparison.Ordinal));
        Assert.Contains(_replies, r => r.Contains("No player matches \"Albert\"", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("t")]
    [InlineData("ta")]
    [InlineData("TA")]
    public void PartOfANicknameShorterThanThreeCharactersIsNotMatched(string query)
    {
        AddPlayers();

        _ = _commands.OnKick(Command(Admin, query));

        Assert.Empty(_requests.Sent);
        Assert.Contains(_replies, r => r.Contains($"No player is named \"{query}\". To match part of a nickname, type at least 3 characters",
            StringComparison.Ordinal));
    }

    [Fact]
    public async Task PartOfANicknameOfThreeCharactersIsMatched()
    {
        AddPlayers();
        _requests.Respond(new AdminKickPlayerResponse { Success = true });

        await _commands.OnKick(Command(Admin, "two"));

        Assert.Equal(OtherSteamId, Assert.IsType<AdminKickPlayerRequest>(Assert.Single(_requests.Sent).Payload).SteamId);
    }

    [Theory]
    [InlineData("X")]
    [InlineData("x")]
    [InlineData("\"X\"")]
    public async Task PlayerWithAOneLetterNicknameIsBannedByTheirExactNickname(string query)
    {
        AddPlayers();
        _players.Add(TestGameServer.Player(slot: 8, steamId: ShortNameSteamId) with { Name = "X" });
        _requests.Respond(new AdminBanPlayerResponse { Success = true });

        await _commands.OnBan(Command(Admin, $"{query} 1d"));

        Assert.Equal(ShortNameSteamId, Assert.IsType<AdminBanPlayerRequest>(Assert.Single(_requests.Sent).Payload).SteamId);
        _game.Received(1).KickPlayer(8, NetworkDisconnectionReason.NETWORK_DISCONNECT_KICKBANADDED);
    }

    [Fact]
    public async Task PlayerWithAOneLetterNicknameIsBannedByTheirSteamId()
    {
        AddPlayers();
        _players.Add(TestGameServer.Player(slot: 8, steamId: ShortNameSteamId) with { Name = "X" });
        _requests.Respond(new AdminBanPlayerResponse { Success = true });

        await _commands.OnBan(Command(Admin, $"{ShortNameSteamId} permanent"));

        Assert.Equal(ShortNameSteamId, Assert.IsType<AdminBanPlayerRequest>(Assert.Single(_requests.Sent).Payload).SteamId);
    }

    [Fact]
    public async Task SteamIdOfNoPlayerFallsBackToTheNickname()
    {
        AddPlayers();
        _players.Add(TestGameServer.Player(slot: 9, steamId: ShortNameSteamId) with { Name = AbsentSteamId.ToString(CultureInfo.InvariantCulture) });
        _requests.Respond(new AdminKickPlayerResponse { Success = true });

        await _commands.OnKick(Command(Admin, AbsentSteamId.ToString(CultureInfo.InvariantCulture)));

        Assert.Equal(ShortNameSteamId, Assert.IsType<AdminKickPlayerRequest>(Assert.Single(_requests.Sent).Payload).SteamId);
    }

    [Fact]
    public void KickBySteamIdOfAPlayerWhoIsNotOnTheServerIsRejected()
    {
        AddPlayers();

        _ = _commands.OnKick(Command(Admin, AbsentSteamId.ToString(CultureInfo.InvariantCulture)));

        Assert.Empty(_requests.Sent);
        Assert.Contains($"[Rconix] No player matches \"{AbsentSteamId}\".", _replies);
    }

    [Fact]
    public async Task PlayerWhoIsNotOnTheServerIsBannedByTheirSteamId()
    {
        AddPlayers();
        _requests.Respond(new AdminBanPlayerResponse { Success = true });

        await _commands.OnBan(Command(Admin, $"{AbsentSteamId} 1d Ban evasion"));

        AdminBanPlayerRequest request = Assert.IsType<AdminBanPlayerRequest>(Assert.Single(_requests.Sent).Payload);
        Assert.Equal(AdminSteamId, request.ActorSteamId);
        Assert.Equal("AdminPlayer", request.ActorNickname);
        Assert.Equal(AbsentSteamId, request.SteamId);
        Assert.Null(request.Nickname);
        Assert.Equal(86400, request.DurationSeconds);
        Assert.Equal("Ban evasion", request.Reason);
        _game.DidNotReceiveWithAnyArgs().KickPlayer(default, default);
        await WaitForChatAsync(1, $"Banned {AbsentSteamId} for 1d.");
        Assert.DoesNotContain(_game.ReceivedCalls(), call =>
            call.GetMethodInfo().Name == nameof(IGameServer.PrintToChat) &&
            Plain((string)call.GetArguments()[1]!).Contains("already left", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AbsentPlayerWhoJoinedBeforeTheBanWasApprovedIsKicked()
    {
        AddPlayers();
        _requests.Respond(new AdminBanPlayerResponse { Success = true }, beforeResponding: () =>
            _players.Add(TestGameServer.Player(slot: 9, steamId: AbsentSteamId) with { Name = "Returning" }));

        await _commands.OnBan(Command(null, $"{AbsentSteamId} permanent"));

        Assert.Equal(0UL, Assert.IsType<AdminBanPlayerRequest>(Assert.Single(_requests.Sent).Payload).ActorSteamId);
        _game.Received(1).KickPlayer(9, NetworkDisconnectionReason.NETWORK_DISCONNECT_KICKBANADDED);
    }

    [Fact]
    public void AbsentPlayerWithHigherImmunityCannotBeBanned()
    {
        AddPlayers();
        _game.CanTarget(AdminSteamId, AbsentSteamId).Returns(false);

        _ = _commands.OnBan(Command(Admin, $"{AbsentSteamId} 1d"));

        Assert.Empty(_requests.Sent);
        Assert.Contains($"[Rconix] You cannot ban {AbsentSteamId}: their immunity is higher than yours.", _replies);
    }

    [Fact]
    public void AbsentPlayerCannotBeBannedWithoutThePermission()
    {
        AddPlayers();
        _game.HasPermission(AdminSteamId, PlayerModerationService.BanPermission).Returns(false);

        _ = _commands.OnBan(Command(Admin, $"{AbsentSteamId} 1d"));

        Assert.Empty(_requests.Sent);
        Assert.Contains("[Rconix] You do not have permission to use this command.", _replies);
    }

    [Theory]
    [InlineData("12345678901234567")]
    [InlineData("76561197960265728")]
    [InlineData("7656119800000300")]
    public void NumberThatIsNoSteamIdIsNotBanned(string query)
    {
        AddPlayers();

        _ = _commands.OnBan(Command(Admin, $"{query} 1d"));

        Assert.Empty(_requests.Sent);
        Assert.Contains($"[Rconix] No player matches \"{query}\".", _replies);
    }

    [Fact]
    public void BanWithAnUnterminatedQuoteTakesTheRestAsTheTargetAndShowsTheUsage()
    {
        AddPlayers();

        _ = _commands.OnBan(Command(Admin, "\"Target Player Two 1d"));

        Assert.Empty(_requests.Sent);
        Assert.Contains(_replies, r => r.StartsWith("[Rconix] Usage: css_ban", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("\"Target Player Two 1d", "Target Player Two 1d", "")]
    [InlineData("  \"Bob\"  1d  Spam  ", "Bob", "  1d  Spam  ")]
    [InlineData("Bob 1d", "Bob", " 1d")]
    [InlineData("\"\" 1d", "", " 1d")]
    public void TokensAreTakenOffTheText(string text, string token, string rest)
    {
        Assert.Equal(token, AdminCommands.NextToken(ref text));
        Assert.Equal(rest, text);
    }

    [Fact]
    public void NoTokenIsLeftInBlankText()
    {
        string text = "   ";

        Assert.Null(AdminCommands.NextToken(ref text));
        Assert.Equal("", text);
    }

    [Theory]
    [InlineData("76561197960265729", true)]
    [InlineData("76561198000003099", true)]
    [InlineData("76561202255233023", true)]
    [InlineData("76561202255233024", false)]
    [InlineData("76561197960265728", false)]
    [InlineData("12345678901234567", false)]
    [InlineData("7656119800000309", false)]
    [InlineData("765611980000030990", false)]
    [InlineData("+7656119800000309", false)]
    [InlineData("TargetPlayer", false)]
    [InlineData("STEAM_0:1:19868685", true)]
    [InlineData("[U:1:39737371]", true)]
    [InlineData("39737371", false)]
    [InlineData("0", false)]
    [InlineData("4294967296", false)]
    [InlineData("STEAM_0:0:0", false)]
    [InlineData("STEAM_0:2:19868685", false)]
    [InlineData("STEAM_2:1:19868685", false)]
    [InlineData("STEAM_0:1", false)]
    [InlineData("STEAM_0:1:2147483648", false)]
    [InlineData("[U:1:39737371", false)]
    [InlineData("[U:2:39737371]", false)]
    [InlineData("[G:1:39737371]", false)]
    [InlineData("[U:1:4294967296]", false)]
    public void SteamIdsAreRecognized(string text, bool isSteamId)
    {
        Assert.Equal(isSteamId, AdminCommands.TryParseSteamId(text, out _));
    }

    [Theory]
    [InlineData("76561198000003099")]
    [InlineData("STEAM_0:1:19868685")]
    [InlineData("STEAM_1:1:19868685")]
    [InlineData("steam_0:1:19868685")]
    [InlineData("[U:1:39737371]")]
    [InlineData("U:1:39737371")]
    [InlineData("[u:1:39737371]")]
    public void SteamIdsAreConvertedToSteamId64(string text)
    {
        Assert.True(AdminCommands.TryParseSteamId(text, out ulong steamId));
        Assert.Equal(76561198000003099UL, steamId);
    }

    [Theory]
    [InlineData("permanent", 0)]
    [InlineData("PERMANENT", 0)]
    [InlineData("1s", 1)]
    [InlineData("1m", 60)]
    [InlineData("1h", 3600)]
    [InlineData("1d", 86400)]
    [InlineData("1w", 604800)]
    [InlineData("1d6h", 108000)]
    [InlineData("1w2d3h4m5s", 604800 + 2 * 86400 + 3 * 3600 + 4 * 60 + 5)]
    [InlineData("90M", 5400)]
    [InlineData("1mo", 2592000)]
    [InlineData("2MO", 5184000)]
    [InlineData("1mo2w", 2592000 + 1209600)]
    [InlineData("1h1mo1m", 3600 + 2592000 + 60)]
    public void DurationsAreParsed(string text, long seconds)
    {
        Assert.True(AdminCommands.TryParseDuration(text, out long parsed));
        Assert.Equal(seconds, parsed);
    }

    [Theory]
    [InlineData("")]
    [InlineData("10")]
    [InlineData("0s")]
    [InlineData("1d6")]
    [InlineData("h")]
    [InlineData("1y")]
    [InlineData("-1h")]
    [InlineData("1 h")]
    [InlineData("1mon")]
    [InlineData("mo")]
    [InlineData("99999999999999999999w")]
    [InlineData("9999999999999999w")]
    public void InvalidDurationsAreRejected(string text)
    {
        Assert.False(AdminCommands.TryParseDuration(text, out _));
    }

    [Theory]
    [InlineData(0, "")]
    [InlineData(45, "45s")]
    [InlineData(108000, "1d 6h")]
    [InlineData(90061, "1d 1h 1m 1s")]
    [InlineData(2592000 + 86400 * 3 + 3600, "1mo 3d 1h")]
    public void BanDurationsAreDescribedInShort(long seconds, string description)
    {
        Assert.Equal(description, _game.ShortDuration(null, seconds));
    }

    private void AddPlayers()
    {
        _players.Add(TestGameServer.Player(slot: 1, steamId: AdminSteamId) with { Name = "AdminPlayer" });
        _players.Add(TestGameServer.Player(slot: 4, steamId: TargetSteamId) with { Name = "TargetPlayer" });
        _players.Add(TestGameServer.Player(slot: 6, steamId: OtherSteamId) with { Name = "Target Player Two" });
    }

    private GameCommand Command(GamePlayer? caller, string args) => new(caller, args, Record);

    /// <summary>
    /// Records a reply as the player reads it, without its chat colors.
    /// </summary>
    private void Record(string reply) => _replies.Add(Plain(reply));

    private static string Plain(string message) => string.Concat(message.Where(c => !char.IsControl(c))).TrimStart();

    private async Task WaitForChatAsync(int slot, string messagePart)
    {
        await TestExtensions.WaitUntilAsync(() => _game.ReceivedCalls().Any(call =>
            call.GetMethodInfo().Name == nameof(IGameServer.PrintToChat) &&
            (int)call.GetArguments()[0]! == slot &&
            Plain((string)call.GetArguments()[1]!).Contains(messagePart, StringComparison.Ordinal)));
    }

    public void Dispose() => _gameThread.Dispose();
}
