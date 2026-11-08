using CounterStrikeSharp.API;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using NSubstitute;
using RconixAgent.Game;
using RconixAgent.Menus;
using RconixAgent.Tests.Support;

namespace RconixAgent.Tests.Menus;

public sealed class MenuManagerTests : IDisposable
{
    private const int Slot = 2;

    private readonly GameThread _gameThread = new();
    private readonly IGameServer _game;
    private readonly FakeLogger _logger = new();
    private readonly MenuManager _menus;
    private readonly GamePlayer _player = TestGameServer.Player(slot: Slot);
    private readonly List<string> _selected = [];
    private string? _html;
    private Func<int, string, bool>? _chat;
    private PlayerButtons _buttons;

    public MenuManagerTests()
    {
        _game = TestGameServer.Create(_gameThread);
        _game.FindPlayer(_player.SteamId).Returns(_ => _player);
        _game.GetButtons(Slot).Returns(_ => _buttons);
        _game.When(g => g.PrintToCenterHtml(Slot, Arg.Any<string>())).Do(call => _html = call.ArgAt<string>(1));
        _game.When(g => g.RegisterChatListener(Arg.Any<Func<int, string, bool>>()))
            .Do(call => _chat = call.Arg<Func<int, string, bool>>());
        _menus = new MenuManager(_game, _logger);
        _menus.Register();
    }

    [Fact]
    public void OpenShowsTheMenuAndFreezesThePlayer()
    {
        _menus.Open(_player, () => Menu("First", "Second"));

        Assert.True(_menus.IsOpen(Slot));
        Assert.Contains(">Title</font>", _html, StringComparison.Ordinal);
        Assert.Contains("▶ First ◀", _html, StringComparison.Ordinal);
        Assert.Contains(">Second</font>", _html, StringComparison.Ordinal);
        Assert.Contains("W/S Move · E Select · A Back · R Close", _html, StringComparison.Ordinal);
        _game.Received().SetMovementFrozen(Slot, true);
    }

    [Fact]
    public void SAndWMoveTheSelectionAndWrapAround()
    {
        _menus.Open(_player, () => Menu("First", "Second", "Third"));

        Press(PlayerButtons.Back);
        Assert.Contains("▶ Second ◀", _html, StringComparison.Ordinal);

        Press(PlayerButtons.Back);
        Press(PlayerButtons.Back);
        Assert.Contains("▶ First ◀", _html, StringComparison.Ordinal);

        Press(PlayerButtons.Forward);
        Assert.Contains("▶ Third ◀", _html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(PlayerButtons.Use)]
    [InlineData(PlayerButtons.Moveright)]
    public void EOrDSelectsTheItem(PlayerButtons button)
    {
        _menus.Open(_player, () => Menu("First", "Second"));

        Press(PlayerButtons.Back);
        Press(button);

        Assert.Equal(["Second"], _selected);
    }

    [Fact]
    public void KeysHeldDownWhenTheMenuOpensAreNotPresses()
    {
        _buttons = PlayerButtons.Use;
        _menus.Open(_player, () => Menu("First"));

        Tick();
        Tick();
        Assert.Empty(_selected);

        _buttons = default;
        Tick();
        Press(PlayerButtons.Use);
        Assert.Equal(["First"], _selected);
    }

    [Fact]
    public void KeyHeldDownIsPressedOnlyOnce()
    {
        _menus.Open(_player, () => Menu("First", "Second", "Third"));

        _buttons = PlayerButtons.Back;
        Tick();
        Tick();
        Tick();

        Assert.Contains("▶ Second ◀", _html, StringComparison.Ordinal);
    }

    [Fact]
    public void KeysAreReadFromTheGameOnEveryTick()
    {
        _menus.Open(_player, () => Menu("First"));

        Tick();

        _game.Received(2).GetButtons(Slot);
    }

    [Fact]
    public void ABacksToThePreviousScreenRebuiltAndClosesFromTheFirst()
    {
        int builds = 0;
        _menus.Open(_player, () =>
        {
            builds++;
            return Menu("First", "Second");
        });
        Press(PlayerButtons.Back);
        _menus.Push(Slot, () => new Menu("Inner", [new MenuItem("Deep", () => { })]));
        Assert.Contains("Inner", _html, StringComparison.Ordinal);

        Press(PlayerButtons.Moveleft);
        Assert.Equal(2, builds);
        Assert.Contains("▶ Second ◀", _html, StringComparison.Ordinal);

        Press(PlayerButtons.Moveleft);
        Assert.False(_menus.IsOpen(Slot));
        Assert.Equal(MenuManager.ClearHtml, _html);
        _game.Received().SetMovementFrozen(Slot, false);
    }

    [Fact]
    public void RClosesTheMenu()
    {
        _menus.Open(_player, () => Menu("First"));

        Press(PlayerButtons.Reload | PlayerButtons.Use);

        Assert.False(_menus.IsOpen(Slot));
        Assert.Empty(_selected);
        Assert.Equal(MenuManager.ClearHtml, _html);
    }

    [Fact]
    public void LongListsScrollAndShowThePosition()
    {
        _menus.Open(_player, () => Menu("1", "2", "3", "4", "5", "6", "7", "8"));
        for (int i = 0; i < 6; i++)
        {
            Press(PlayerButtons.Back);
        }

        Assert.Contains("▶ 7 ◀", _html, StringComparison.Ordinal);
        Assert.Contains("7/8", _html, StringComparison.Ordinal);
        Assert.DoesNotContain(">3</font>", _html, StringComparison.Ordinal);
        Assert.Contains(">4</font>", _html, StringComparison.Ordinal);
        Assert.Contains(">8</font>", _html, StringComparison.Ordinal);
    }

    [Fact]
    public void LabelsAreEscapedAndCutShort()
    {
        _menus.Open(_player, () => Menu("<font color='red'>x</font>", new string('a', 40)));

        Assert.DoesNotContain("<font color='red'>", _html, StringComparison.Ordinal);
        Assert.Contains("&lt;font color=&#39;red&#39;&gt;x&lt;/font&gt;", _html, StringComparison.Ordinal);
        Assert.Contains(">" + new string('a', MenuManager.MaxLabelLength - 1) + "…</font>", _html, StringComparison.Ordinal);
    }

    [Fact]
    public void AccentedLettersAndSymbolsAreNotEscaped()
    {
        _menus.Open(_player, () => new Menu("Admin · Ban", [new MenuItem("Joué & Ünal", () => { })], Subtitle: "Line one\nLine two"));

        Assert.Contains(">Admin · Ban</font>", _html, StringComparison.Ordinal);
        Assert.Contains("Joué &amp; Ünal", _html, StringComparison.Ordinal);
        Assert.Contains(">Line one</font><br>", _html, StringComparison.Ordinal);
        Assert.Contains(">Line two</font><br>", _html, StringComparison.Ordinal);
    }

    [Fact]
    public void EmptyMenuShowsItsEmptyTextAndSelectsNothing()
    {
        _menus.Open(_player, () => new Menu("Title", [], EmptyText: "Nobody"));

        Press(PlayerButtons.Use);

        Assert.Contains(">Nobody</font>", _html, StringComparison.Ordinal);
        Assert.True(_menus.IsOpen(Slot));
    }

    [Fact]
    public void TickShowsTheMenuAgainAndForgetsPlayersWhoLeft()
    {
        _menus.Open(_player, () => Menu("First"));
        _html = null;

        Tick();
        Assert.Contains("▶ First ◀", _html, StringComparison.Ordinal);

        _game.FindPlayer(_player.SteamId).Returns((GamePlayer?)null);
        _html = null;
        Tick();
        Assert.Null(_html);
        Assert.False(_menus.IsOpen(Slot));
    }

    [Fact]
    public void DisconnectingPlayerLosesTheirMenu()
    {
        _menus.Open(_player, () => Menu("First"));

        _game.PlayerDisconnected += Raise.EventWith(new PlayerDisconnectedEventArgs(_player, 1, 0));

        Assert.False(_menus.IsOpen(Slot));
    }

    [Fact]
    public void FailingItemClosesTheMenuAndIsLogged()
    {
        _menus.Open(_player, () => new Menu("Title", [new MenuItem("Boom", () => throw new InvalidOperationException("boom"))]));

        Press(PlayerButtons.Use);

        Assert.False(_menus.IsOpen(Slot));
        _logger.AssertLogged(LogLevel.Error, "A menu item of player");
    }

    [Fact]
    public void DisposeClosesTheMenusAndStopsListening()
    {
        _menus.Open(_player, () => Menu("First"));

        _menus.Dispose();
        Press(PlayerButtons.Use);

        Assert.False(_menus.IsOpen(Slot));
        Assert.Empty(_selected);
        _game.Received().SetMovementFrozen(Slot, false);
    }

    [Fact]
    public void ScreenWaitingForTextTakesTheNextChatMessageTrimmedAndHidesIt()
    {
        List<string> typed = [];
        _menus.Open(_player, () => new Menu("Title", [], EmptyText: "Type it", TextInput: typed.Add));

        Assert.Contains("Type in chat · A Back · R Close", _html, StringComparison.Ordinal);
        Assert.True(_chat!(Slot, "  hello  "));
        Assert.True(_chat(Slot, "   "));
        Assert.Equal(["hello"], typed);
    }

    [Theory]
    [InlineData("!admin")]
    [InlineData("/ban x 1h")]
    public void ChatCommandsPassThroughAScreenWaitingForText(string message)
    {
        List<string> typed = [];
        _menus.Open(_player, () => new Menu("Title", [], TextInput: typed.Add));

        Assert.False(_chat!(Slot, message));
        Assert.Empty(typed);
    }

    [Fact]
    public void ChatOfOtherPlayersAndAfterDisposeIsLeftAlone()
    {
        List<string> typed = [];
        _menus.Open(_player, () => new Menu("Title", [], TextInput: typed.Add));

        Assert.False(_chat!(Slot + 1, "hello"));
        _menus.Dispose();
        Assert.False(_chat(Slot, "hello"));
        Assert.Empty(typed);
    }

    private Menu Menu(params string[] labels) =>
        new("Title", labels.Select(label => new MenuItem(label, () => _selected.Add(label))).ToList());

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

    public void Dispose() => _gameThread.Dispose();
}
