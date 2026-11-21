using System.Globalization;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.ValveConstants.Protobuf;
using Microsoft.Extensions.Logging.Testing;
using NSubstitute;
using Microsoft.Extensions.Logging;
using RconixAgent.Commands;
using RconixAgent.Config;
using RconixAgent.Game;
using RconixAgent.Localization;
using RconixAgent.Menus;
using RconixAgent.Protocol;
using RconixAgent.Protocol.Models;
using RconixAgent.Services;
using RconixAgent.Tests.Support;

namespace RconixAgent.Tests.Commands;

/// <summary>
/// The admin menu together with the menu manager and the moderation service.
/// </summary>
public sealed class AdminMenuTests : IDisposable
{
    private const int AdminSlot = 1;
    private const ulong AdminSteamId = 76561198000004001;
    private const ulong TargetSteamId = 76561198000004002;
    private const ulong OtherSteamId = 76561198000004003;
    private const ulong ImmuneSteamId = 76561198000004004;
    private const ulong AbsentSteamId = 76561198000004099;

    private readonly GameThread _gameThread = new();
    private readonly IGameServer _game;
    private readonly FakeRequestSender _requests = new();
    private readonly MenuManager _menus;
    private readonly AdminMenu _adminMenu;
    private readonly List<GamePlayer> _players = [];
    private readonly List<string> _replies = [];
    private readonly FakeLogger _logger = new();
    private string _html = "";
    private Func<int, string, bool>? _chat;
    private PlayerButtons _buttons;

    public AdminMenuTests()
    {
        _game = TestGameServer.Create(_gameThread);
        _game.GetPlayers().Returns(_ => _players.ToList());
        _game.FindPlayer(Arg.Any<ulong>()).Returns(call => _players.Find(p => p.SteamId == call.Arg<ulong>()));
        _game.HasPermission(AdminSteamId, Arg.Any<string>()).Returns(true);
        _game.CanTarget(Arg.Any<ulong>(), Arg.Any<ulong>()).Returns(true);
        _game.CanTarget(AdminSteamId, ImmuneSteamId).Returns(false);
        _game.GetButtons(AdminSlot).Returns(_ => _buttons);
        _game.When(g => g.PrintToCenterHtml(AdminSlot, Arg.Any<string>())).Do(call => _html = call.ArgAt<string>(1));

        _game.When(g => g.RegisterChatListener(Arg.Any<Func<int, string, bool>>()))
            .Do(call => _chat = call.Arg<Func<int, string, bool>>());

        _menus = new MenuManager(_game, _logger);
        _menus.Register();
        _adminMenu = CreateAdminMenu(new AgentConfig());

        _players.Add(TestGameServer.Player(slot: AdminSlot, steamId: AdminSteamId) with { Name = "AdminPlayer" });
        _players.Add(TestGameServer.Player(slot: 4, steamId: TargetSteamId) with { Name = "TargetPlayer" });
        _players.Add(TestGameServer.Player(slot: 6, steamId: OtherSteamId) with { Name = "Another <b>One</b>" });
        _players.Add(TestGameServer.Player(slot: 7, steamId: ImmuneSteamId) with { Name = "ImmunePlayer" });
        _players.Add(TestGameServer.Bot(slot: 8));
        _gameThread.StartWorldUpdates();
    }

    private GamePlayer Admin => _players.Single(p => p.SteamId == AdminSteamId);

    [Fact]
    public void RegistersTheRconixAndAdminCommands()
    {
        _adminMenu.Register();

        _game.Received(1).RegisterCommand("css_rconix", Arg.Any<string>(), Arg.Any<Action<GameCommand>>());
        _game.Received(1).RegisterCommand("css_admin", Arg.Any<string>(), Arg.Any<Action<GameCommand>>());
    }

    [Fact]
    public void MenuIsShownInTheLanguageTheAdminChoseInCounterStrikeSharp()
    {
        _game.GetLanguage(AdminSlot).Returns(CultureInfo.GetCultureInfo("ru-RU"));

        Open();

        Assert.Contains(">Rconix Админ</font>", _html, StringComparison.Ordinal);
        Assert.Equal(["Кикнуть игрока", "Забанить игрока"], Items());
        Assert.Contains("W/S Выбор · E Ок · A Назад · R Закрыть", _html, StringComparison.Ordinal);

        Press(PlayerButtons.Back);
        Press(PlayerButtons.Use);                                // Забанить игрока
        Press(PlayerButtons.Use);                                // Ввести Steam ID…
        Assert.Contains("Введите его Steam ID в чат", _html, StringComparison.Ordinal);
        Assert.Contains("Введите в чат · A Назад · R Закрыть", _html, StringComparison.Ordinal);

        Assert.True(Chat("abc"));
        _game.Received(1).PrintToChat(AdminSlot, Arg.Is<string>(m => m.Contains("— не Steam ID", StringComparison.Ordinal)));
    }

    [Fact]
    public void ServerConsoleCannotOpenTheMenu()
    {
        _adminMenu.OnOpen(new GameCommand(null, "", Record));

        Assert.Contains(_replies, r => r.Contains("can only be opened in game", StringComparison.Ordinal));
    }

    [Fact]
    public void PlayerWhoseSteamIdIsNotAuthorizedCannotOpenTheMenu()
    {
        _adminMenu.OnOpen(new GameCommand(Admin with { AuthorizedSteamId = null }, "", Record));

        Assert.False(_menus.IsOpen(AdminSlot));
        Assert.Contains(_replies, r => r.Contains("has not been verified", StringComparison.Ordinal));
    }

    [Fact]
    public void PlayerWithoutKickOrBanPermissionCannotOpenTheMenu()
    {
        _game.HasPermission(AdminSteamId, Arg.Any<string>()).Returns(false);

        Open();

        Assert.False(_menus.IsOpen(AdminSlot));
        Assert.Contains(_replies, r => r.Contains("You do not have permission", StringComparison.Ordinal));
    }

    [Fact]
    public void MenuOffersOnlyWhatTheAdminIsAllowedToDo()
    {
        _game.HasPermission(AdminSteamId, PlayerModerationService.BanPermission).Returns(false);

        Open();

        Assert.Contains("Kick player", _html, StringComparison.Ordinal);
        Assert.DoesNotContain("Ban player", _html, StringComparison.Ordinal);
    }

    [Fact]
    public void PlayerListLeavesOutTheAdminBotsAndPlayersWithHigherImmunity()
    {
        Open();
        Press(PlayerButtons.Use);

        Assert.Contains("TargetPlayer", _html, StringComparison.Ordinal);
        Assert.Contains("Another &lt;b&gt;One&lt;/b&gt;", _html, StringComparison.Ordinal);
        Assert.DoesNotContain("AdminPlayer", _html, StringComparison.Ordinal);
        Assert.DoesNotContain("ImmunePlayer", _html, StringComparison.Ordinal);
        Assert.DoesNotContain("Albert", _html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task KickIsConfirmedThenSentAndThePlayerKickedOnceApproved()
    {
        _requests.Respond(new AdminKickPlayerResponse { Success = true });
        Open();

        Press(PlayerButtons.Use);                                // Kick player
        Press(PlayerButtons.Back);                               // "Another <b>One</b>" sorts first
        Press(PlayerButtons.Use);                                // TargetPlayer
        Assert.Contains("Kick TargetPlayer?", _html, StringComparison.Ordinal);
        Press(PlayerButtons.Use);                                // Yes, kick

        Assert.False(_menus.IsOpen(AdminSlot));
        AdminKickPlayerRequest request = Assert.IsType<AdminKickPlayerRequest>(Assert.Single(_requests.Sent).Payload);
        Assert.Equal(AdminSteamId, request.ActorSteamId);
        Assert.Equal(TargetSteamId, request.SteamId);
        await TestExtensions.WaitUntilAsync(() => _game.ReceivedCalls().Any(c => c.GetMethodInfo().Name == nameof(IGameServer.KickPlayer)));
        _game.Received(1).KickPlayer(4, NetworkDisconnectionReason.NETWORK_DISCONNECT_KICKED);
    }

    [Fact]
    public void DecliningTheKickGoesBackToThePlayerList()
    {
        Open();
        Press(PlayerButtons.Use);
        Press(PlayerButtons.Use);
        Press(PlayerButtons.Back);                               // No, go back
        Press(PlayerButtons.Use);

        Assert.Empty(_requests.Sent);
        Assert.Contains("Kick player", _html, StringComparison.Ordinal);
        Assert.Contains("TargetPlayer", _html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BanWithAChosenDurationAndReasonIsSent()
    {
        _requests.Respond(new AdminBanPlayerResponse { Success = true });
        Open();

        Press(PlayerButtons.Back);                               // Ban player
        Press(PlayerButtons.Use);
        Press(PlayerButtons.Back);
        Press(PlayerButtons.Back);                               // TargetPlayer, after Enter Steam ID… and Another <b>One</b>
        Press(PlayerButtons.Use);
        Press(PlayerButtons.Back);                               // 1 day
        Press(PlayerButtons.Back);
        Press(PlayerButtons.Use);
        Press(PlayerButtons.Use);                                // Cheating
        Assert.Contains(">Ban TargetPlayer?</font>", _html, StringComparison.Ordinal);
        Assert.Contains($">Steam ID: {TargetSteamId}</font>", _html, StringComparison.Ordinal);
        Assert.Contains(">For 1 day · Cheating</font>", _html, StringComparison.Ordinal);
        Press(PlayerButtons.Use);                                // Yes, ban

        Assert.False(_menus.IsOpen(AdminSlot));
        AdminBanPlayerRequest request = Assert.IsType<AdminBanPlayerRequest>(Assert.Single(_requests.Sent).Payload);
        Assert.Equal(TargetSteamId, request.SteamId);
        Assert.Equal("TargetPlayer", request.Nickname);
        Assert.Equal(86400, request.DurationSeconds);
        Assert.Equal("Cheating", request.Reason);
        await TestExtensions.WaitUntilAsync(() => _game.ReceivedCalls().Any(c => c.GetMethodInfo().Name == nameof(IGameServer.KickPlayer)));
        _game.Received(1).KickPlayer(4, NetworkDisconnectionReason.NETWORK_DISCONNECT_KICKBANADDED);
    }

    [Fact]
    public void PlayerWhoLeftWhileTheAdminChoseIsBannedBySteamId()
    {
        _requests.Respond(new AdminBanPlayerResponse { Success = true });
        Open();
        Press(PlayerButtons.Back);                               // Ban player
        Press(PlayerButtons.Use);
        Press(PlayerButtons.Back);
        Press(PlayerButtons.Back);                               // TargetPlayer, after Enter Steam ID… and Another <b>One</b>
        Press(PlayerButtons.Use);
        Press(PlayerButtons.Forward);                            // Permanent, before Custom duration…
        Press(PlayerButtons.Forward);
        Press(PlayerButtons.Use);
        Press(PlayerButtons.Forward);                            // No reason
        Press(PlayerButtons.Use);

        _players.RemoveAll(p => p.SteamId == TargetSteamId);
        Press(PlayerButtons.Use);

        AdminBanPlayerRequest request = Assert.IsType<AdminBanPlayerRequest>(Assert.Single(_requests.Sent).Payload);
        Assert.Equal(TargetSteamId, request.SteamId);
        Assert.Null(request.Nickname);
        Assert.Equal(0, request.DurationSeconds);
        Assert.Null(request.Reason);
    }

    [Fact]
    public void KickOfAPlayerWhoLeftIsNotSent()
    {
        Open();
        Press(PlayerButtons.Use);
        Press(PlayerButtons.Back);
        Press(PlayerButtons.Use);

        _players.RemoveAll(p => p.SteamId == TargetSteamId);
        Press(PlayerButtons.Use);

        Assert.Empty(_requests.Sent);
        _game.Received(1).PrintToChat(AdminSlot, Arg.Is<string>(m => m.Contains("has already left the server", StringComparison.Ordinal)));
    }

    [Fact]
    public void AdminWhoLostThePermissionMeanwhileIsRefused()
    {
        Open();
        Press(PlayerButtons.Use);
        Press(PlayerButtons.Back);
        Press(PlayerButtons.Use);

        _game.HasPermission(AdminSteamId, PlayerModerationService.KickPermission).Returns(false);
        Press(PlayerButtons.Use);

        Assert.Empty(_requests.Sent);
        _game.Received(1).PrintToChat(AdminSlot, Arg.Is<string>(m => m.Contains("You do not have permission", StringComparison.Ordinal)));
    }

    [Fact]
    public void BanDurationsAndReasonsComeFromTheConfigFollowedByTheCustomOnes()
    {
        AdminMenu adminMenu = CreateAdminMenu(new AgentConfig { BanDurations = ["90m", "2w"], BanReasons = ["Aimbot"] });
        adminMenu.OnOpen(new GameCommand(Admin, "", Record, IsChat: true));
        Press(PlayerButtons.Back);                               // Ban player
        Press(PlayerButtons.Use);
        Press(PlayerButtons.Back);                               // Another <b>One</b>, after Enter Steam ID…
        Press(PlayerButtons.Use);

        Assert.Equal(["1 hour 30 minutes", "2 weeks", "Custom duration…"], Items());
        Press(PlayerButtons.Use);
        Assert.Equal(["Aimbot", "Custom reason…", "No reason"], Items());
    }

    [Fact]
    public void InvalidBanDurationsAndReasonsOfTheConfigAreLeftOutWithAWarning()
    {
        AdminMenu adminMenu = CreateAdminMenu(
            new AgentConfig { BanDurations = ["forever", " 1d ", "0m"], BanReasons = ["  ", new string('é', 65), " Wallhack "] });
        adminMenu.OnOpen(new GameCommand(Admin, "", Record, IsChat: true));
        Press(PlayerButtons.Back);
        Press(PlayerButtons.Use);
        Press(PlayerButtons.Back);                               // Another <b>One</b>, after Enter Steam ID…
        Press(PlayerButtons.Use);

        Assert.Equal(["1 day", "Custom duration…"], Items());
        Press(PlayerButtons.Use);
        Assert.Equal(["Wallhack", "Custom reason…", "No reason"], Items());
        _logger.AssertLogged(LogLevel.Warning, "Ignoring the ban duration \"forever\"");
        _logger.AssertLogged(LogLevel.Warning, "Ignoring the ban duration \"0m\"");
        _logger.AssertLogged(LogLevel.Warning, "Ignoring the ban reason \"  \"");
    }

    [Fact]
    public void CustomDurationAndReasonAreTypedInChatAndHiddenFromIt()
    {
        _requests.Respond(new AdminBanPlayerResponse { Success = true });
        Open();
        Press(PlayerButtons.Back);                               // Ban player
        Press(PlayerButtons.Use);
        Press(PlayerButtons.Back);
        Press(PlayerButtons.Back);                               // TargetPlayer, after Enter Steam ID… and Another <b>One</b>
        Press(PlayerButtons.Use);
        Press(PlayerButtons.Forward);                            // Custom duration…
        Press(PlayerButtons.Use);
        Assert.Contains("Type it in chat", _html, StringComparison.Ordinal);

        Assert.True(Chat("1d6h"));
        Assert.Contains("Ban reason", _html, StringComparison.Ordinal);
        Press(PlayerButtons.Forward);                            // Custom reason…
        Press(PlayerButtons.Forward);
        Press(PlayerButtons.Use);
        Assert.True(Chat("  Spinbot on <b>de_dust2</b>  "));
        Assert.Contains(">For 1 day 6 hours · Spinbot on &lt;b&gt;de_dust2&lt;/b&gt;</font>", _html, StringComparison.Ordinal);
        Press(PlayerButtons.Use);

        AdminBanPlayerRequest request = Assert.IsType<AdminBanPlayerRequest>(Assert.Single(_requests.Sent).Payload);
        Assert.Equal(30 * 3600, request.DurationSeconds);
        Assert.Equal("Spinbot on <b>de_dust2</b>", request.Reason);
    }

    [Fact]
    public void InvalidTypedDurationOrTooLongReasonIsRefusedAndAskedAgain()
    {
        Open();
        Press(PlayerButtons.Back);
        Press(PlayerButtons.Use);
        Press(PlayerButtons.Back);                               // Another <b>One</b>, after Enter Steam ID…
        Press(PlayerButtons.Use);
        Press(PlayerButtons.Forward);                            // Custom duration…
        Press(PlayerButtons.Use);

        Assert.True(Chat("soon"));
        Assert.Contains("Type it in chat", _html, StringComparison.Ordinal);
        _game.Received(1).PrintToChat(AdminSlot, Arg.Is<string>(m => m.Contains("Invalid duration", StringComparison.Ordinal)));

        Assert.True(Chat("permanent"));
        Press(PlayerButtons.Forward);
        Press(PlayerButtons.Forward);
        Press(PlayerButtons.Use);                                // Custom reason…
        Assert.True(Chat(new string('é', 65)));
        Assert.Contains("Type the reason in chat", _html, StringComparison.Ordinal);
        _game.Received(1).PrintToChat(AdminSlot, Arg.Is<string>(m => m.Contains("The reason is too long", StringComparison.Ordinal)));
        Assert.Empty(_requests.Sent);
    }

    [Fact]
    public void ChatIsLeftAloneUnlessTheMenuWaitsForText()
    {
        Open();

        Assert.False(Chat("gg"));
    }

    [Theory]
    [InlineData(0, "Permanent")]
    [InlineData(60, "1 minute")]
    [InlineData(5400, "1 hour 30 minutes")]
    [InlineData(30 * 86400, "1 month")]
    [InlineData(17 * 86400 + 1, "2 weeks 3 days 1 second")]
    public void DurationsAreDescribedInWords(long seconds, string description)
    {
        Assert.Equal(description, _game.DescribeDuration(AdminSlot, seconds));
    }

    [Fact]
    public void KickConfirmationShowsTheSteamId()
    {
        Open();
        Press(PlayerButtons.Use);
        Press(PlayerButtons.Back);
        Press(PlayerButtons.Use);

        Assert.Contains(">Kick TargetPlayer?</font>", _html, StringComparison.Ordinal);
        Assert.Contains($">Steam ID: {TargetSteamId}</font>", _html, StringComparison.Ordinal);
    }

    [Fact]
    public void KickPlayerListHasNoSteamIdEntry()
    {
        Open();
        Press(PlayerButtons.Use);

        Assert.DoesNotContain("Enter Steam ID", _html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PlayerWhoIsNotOnTheServerIsBannedByTheSteamIdTypedInChat()
    {
        _requests.Respond(new AdminBanPlayerResponse { Success = true });
        Open();
        Press(PlayerButtons.Back);                               // Ban player
        Press(PlayerButtons.Use);
        Assert.Equal("Enter Steam ID…", Items()[0]);
        Press(PlayerButtons.Use);
        Assert.Contains("Type their Steam ID in chat", _html, StringComparison.Ordinal);

        Assert.True(Chat(AbsentSteamId.ToString(CultureInfo.InvariantCulture)));
        Assert.Contains($"Ban {AbsentSteamId} for how long?", _html, StringComparison.Ordinal);
        Press(PlayerButtons.Use);                                // 30 minutes
        Press(PlayerButtons.Use);                                // Cheating
        Assert.Contains($">Ban {AbsentSteamId}?</font>", _html, StringComparison.Ordinal);
        Assert.Contains($">Steam ID: {AbsentSteamId} (not on the server)</font>", _html, StringComparison.Ordinal);
        Press(PlayerButtons.Use);

        AdminBanPlayerRequest request = Assert.IsType<AdminBanPlayerRequest>(Assert.Single(_requests.Sent).Payload);
        Assert.Equal(AbsentSteamId, request.SteamId);
        Assert.Null(request.Nickname);
        Assert.Equal(1800, request.DurationSeconds);
        await TestExtensions.WaitUntilAsync(() => _game.ReceivedCalls().Any(c => c.GetMethodInfo().Name == nameof(IGameServer.PrintToChat)));
        _game.DidNotReceiveWithAnyArgs().KickPlayer(default, default);
    }

    [Fact]
    public void SteamIdOfAPlayerOnTheServerIsShownWithTheirNickname()
    {
        Open();
        Press(PlayerButtons.Back);
        Press(PlayerButtons.Use);
        Press(PlayerButtons.Use);

        Assert.True(Chat(TargetSteamId.ToString(CultureInfo.InvariantCulture)));

        Assert.Contains("Ban TargetPlayer for how long?", _html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("nobody", "is not a Steam ID")]
    [InlineData("12345", "is not a Steam ID")]
    [InlineData("76561198000004001", "You cannot ban yourself")]
    [InlineData("76561198000004004", "their immunity is higher than yours")]
    public void TypedSteamIdThatCannotBeBannedIsRefusedAndAskedAgain(string text, string error)
    {
        Open();
        Press(PlayerButtons.Back);
        Press(PlayerButtons.Use);
        Press(PlayerButtons.Use);

        Assert.True(Chat(text));

        Assert.Contains("Type their Steam ID in chat", _html, StringComparison.Ordinal);
        _game.Received(1).PrintToChat(AdminSlot, Arg.Is<string>(m => m.Contains(error, StringComparison.Ordinal)));
    }

    private AdminMenu CreateAdminMenu(AgentConfig config) =>
        new(_game, new PlayerModerationService(_game, _requests, new BannedPlayersCache(0), _logger), _menus, config, _logger);

    private bool Chat(string message) => _chat!(AdminSlot, message);

    /// <summary>
    /// The item labels of the menu shown, without the title, subtitle and key hints.
    /// </summary>
    private List<string> Items() => _html
        .Split("<br>")
        .Where(line => line.Contains("fontSize-sm", StringComparison.Ordinal))
        .Select(line => System.Net.WebUtility.HtmlDecode(line[(line.IndexOf('>') + 1)..line.LastIndexOf('<')]).Trim('▶', '◀', ' '))
        .ToList();

    private void Open() => _adminMenu.OnOpen(new GameCommand(Admin, "", Record, IsChat: true));

    /// <summary>
    /// Presses the keys on one tick and releases them on the next.
    /// </summary>
    private void Press(PlayerButtons buttons)
    {
        _buttons = buttons;
        Tick();
        _buttons = default;
        Tick();
    }

    private void Tick() => _game.Tick += Raise.EventWith(new TickEventArgs(0));

    private void Record(string reply) => _replies.Add(reply);

    public void Dispose() => _gameThread.Dispose();
}
