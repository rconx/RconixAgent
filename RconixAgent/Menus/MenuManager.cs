using System.Globalization;
using System.Text;
using CounterStrikeSharp.API;
using Microsoft.Extensions.Logging;
using RconixAgent.Game;
using RconixAgent.Localization;
using RconixAgent.Utils;

namespace RconixAgent.Menus;

/// <summary>
/// Shows menus in the center of players' screens and lets them navigate with their movement keys: W and S move the
/// selection, E or D selects, A goes back and R closes. While a menu is open, its player is frozen in place so that the
/// keys do not move them. A screen may ask for text instead, which the player types in chat. Everything runs on the main
/// game thread.
/// </summary>
public sealed class MenuManager : IDisposable
{
    /// <summary>
    /// The most items shown at once; the list scrolls to keep the selection in view.
    /// </summary>
    internal const int MaxVisibleItems = 5;

    /// <summary>
    /// The longest label shown, in characters; longer ones, such as long nicknames, are cut short.
    /// </summary>
    internal const int MaxLabelLength = 28;

    internal const string ClearHtml = " ";

    private const string TitleColor = "#5BC0EB";
    private const string SubtitleColor = "#D0D0D0";
    private const string ItemColor = "#FFFFFF";
    private const string SelectedColor = "#FFD700";
    private const string HintColor = "#8C8C8C";

    private readonly IGameServer _game;
    private readonly ILogger _logger;
    private readonly Dictionary<int, Session> _sessions = [];
    private bool _disposed;

    public MenuManager(IGameServer game, ILogger logger)
    {
        _game = game;
        _logger = logger;
    }

    public void Register()
    {
        _game.Tick += OnTick;
        _game.PlayerDisconnected += OnPlayerDisconnected;
        _game.RegisterChatListener(OnChat);
    }

    /// <summary>
    /// Opens a menu for the player, in place of any menu they have open.
    /// </summary>
    /// <param name="build">Builds the first screen; called again whenever the player comes back to it, so that it
    /// shows the current state of the game.</param>
    public void Open(GamePlayer player, Func<Menu> build)
    {
        // Keys already held down, such as Enter after typing !admin, are not taken as presses
        Session session = new(PlayerUtils.ResolveSteamId(player)) { Buttons = _game.GetButtons(player.Slot) };
        session.Screens.Push(new Screen(build));
        _sessions[player.Slot] = session;
        Render(player.Slot, session);
    }

    /// <summary>
    /// Shows another screen on top of the player's menu; going back returns to the current one.
    /// </summary>
    public void Push(int slot, Func<Menu> build)
    {
        if (_sessions.TryGetValue(slot, out Session? session))
        {
            session.Screens.Push(new Screen(build));
            Render(slot, session);
        }
    }

    /// <summary>
    /// Returns to the previous screen, rebuilt; closes the menu from its first screen.
    /// </summary>
    public void Back(int slot)
    {
        if (!_sessions.TryGetValue(slot, out Session? session))
        {
            return;
        }

        if (session.Screens.Count <= 1)
        {
            Close(slot);
            return;
        }

        session.Screens.Pop();
        session.Screens.Peek().Rebuild();
        Render(slot, session);
    }

    public void Close(int slot)
    {
        if (_sessions.Remove(slot))
        {
            _game.SetMovementFrozen(slot, false);
            _game.PrintToCenterHtml(slot, ClearHtml);
        }
    }

    public bool IsOpen(int slot) => _sessions.ContainsKey(slot);

    /// <summary>
    /// Handles the keys pressed since the last tick, then shows the open menus again, as the center HTML fades out
    /// otherwise, and keeps their players frozen, e.g. once they respawn. The keys are read on every tick, rather than
    /// through CounterStrikeSharp's OnPlayerButtonsChanged, as that only sees the player's own pawn, not the observer
    /// pawn they control while dead or spectating.
    /// </summary>
    private void OnTick(object? sender, TickEventArgs e)
    {
        if (_sessions.Count == 0)
        {
            return;
        }

        foreach ((int slot, Session session) in _sessions.ToList())
        {
            // The player may have left without a disconnect event naming them, and another may have their slot now
            if (_game.FindPlayer(session.OwnerSteamId)?.Slot != slot)
            {
                _sessions.Remove(slot);
                continue;
            }

            PlayerButtons buttons = _game.GetButtons(slot);
            PlayerButtons pressed = buttons & ~session.Buttons;
            session.Buttons = buttons;
            if (pressed != default)
            {
                // Each key shows the menu again itself, or closes it
                OnKeysPressed(slot, session, pressed);
                continue;
            }

            _game.SetMovementFrozen(slot, true);
            _game.PrintToCenterHtml(slot, session.Html);
        }
    }

    private void OnKeysPressed(int slot, Session session, PlayerButtons pressed)
    {
        if (pressed.HasFlag(PlayerButtons.Reload))
        {
            Close(slot);
        }
        else if (pressed.HasFlag(PlayerButtons.Moveleft))
        {
            Back(slot);
        }
        else if (pressed.HasFlag(PlayerButtons.Use) || pressed.HasFlag(PlayerButtons.Moveright))
        {
            Select(slot, session);
        }
        else if (pressed.HasFlag(PlayerButtons.Forward))
        {
            session.Screens.Peek().Move(-1);
            Render(slot, session);
        }
        else if (pressed.HasFlag(PlayerButtons.Back))
        {
            session.Screens.Peek().Move(1);
            Render(slot, session);
        }
        else
        {
            Render(slot, session);
        }
    }

    private void Select(int slot, Session session)
    {
        Screen screen = session.Screens.Peek();
        if (screen.Menu.Items.Count == 0)
        {
            return;
        }

        try
        {
            screen.Menu.Items[screen.Selected].Select();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "A menu item of player {SteamId} failed", session.OwnerSteamId);
            Close(slot);
        }
    }

    /// <summary>
    /// Passes the message to the player's menu if it is waiting for text, hiding it from chat; chat commands, such as
    /// !admin, are left alone.
    /// </summary>
    /// <returns>Whether the message was taken by the menu.</returns>
    private bool OnChat(int slot, string message)
    {
        if (_disposed || !_sessions.TryGetValue(slot, out Session? session) ||
            session.Screens.Peek().Menu.TextInput is not Action<string> input)
        {
            return false;
        }

        string text = message.Trim();
        if (text.StartsWith('!') || text.StartsWith('/'))
        {
            return false;
        }

        if (text.Length > 0)
        {
            try
            {
                input(text);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "The menu of player {SteamId} failed to take their text", session.OwnerSteamId);
                Close(slot);
            }
        }
        return true;
    }

    private void OnPlayerDisconnected(object? sender, PlayerDisconnectedEventArgs e)
    {
        if (e.Player != null)
        {
            _sessions.Remove(e.Player.Slot);
        }
    }

    private void Render(int slot, Session session)
    {
        session.Html = ToHtml(session.Screens.Peek(), _game, slot);
        _game.SetMovementFrozen(slot, true);
        _game.PrintToCenterHtml(slot, session.Html);
    }

    /// <summary>
    /// Renders the screen, with the texts of the menu itself in the player's language.
    /// </summary>
    internal static string ToHtml(Screen screen, IGameServer game, int slot)
    {
        Menu menu = screen.Menu;
        StringBuilder html = new();
        AppendLine(html, "fontSize-m", TitleColor, menu.Title);
        if (menu.Subtitle != null)
        {
            foreach (string line in menu.Subtitle.Split('\n'))
            {
                AppendLine(html, "fontSize-s", SubtitleColor, line);
            }
        }

        int count = menu.Items.Count;
        if (count == 0)
        {
            AppendLine(html, "fontSize-sm", HintColor, menu.EmptyText ?? game.Localize(slot, Messages.MenuEmpty));
        }

        // Scroll so that the selection stays in the middle of the visible items where possible
        int first = Math.Clamp(screen.Selected - MaxVisibleItems / 2, 0, Math.Max(0, count - MaxVisibleItems));
        int last = Math.Min(count, first + MaxVisibleItems);
        for (int i = first; i < last; i++)
        {
            bool selected = i == screen.Selected;
            string label = Truncate(menu.Items[i].Text);
            AppendLine(html, "fontSize-sm", selected ? SelectedColor : ItemColor, selected ? $"▶ {label} ◀" : label);
        }

        string position = count > MaxVisibleItems
            ? string.Create(CultureInfo.InvariantCulture, $"   {screen.Selected + 1}/{count}")
            : "";
        string keys = game.Localize(slot, menu.TextInput != null ? Messages.MenuTextKeys : Messages.MenuKeys);
        html.Append(CultureInfo.InvariantCulture,
            $"<font class='fontSize-s' color='{HintColor}'>{Escape(keys)}{position}</font>");
        return html.ToString();
    }

    private static void AppendLine(StringBuilder html, string size, string color, string text) =>
        html.Append(CultureInfo.InvariantCulture,
            $"<font class='{size}' color='{color}'>{Escape(text)}</font><br>");

    /// <summary>
    /// Escapes only the characters that HTML gives a meaning to, leaving accented letters and symbols as they are.
    /// </summary>
    private static string Escape(string text) => text
        .Replace("&", "&amp;", StringComparison.Ordinal)
        .Replace("<", "&lt;", StringComparison.Ordinal)
        .Replace(">", "&gt;", StringComparison.Ordinal)
        .Replace("\"", "&quot;", StringComparison.Ordinal)
        .Replace("'", "&#39;", StringComparison.Ordinal);

    private static string Truncate(string text)
    {
        StringInfo info = new(text);
        return info.LengthInTextElements <= MaxLabelLength
            ? text
            : info.SubstringByTextElements(0, MaxLabelLength - 1) + "…";
    }

    public void Dispose()
    {
        // The chat listener cannot be removed; it ignores messages from now on
        _disposed = true;
        _game.Tick -= OnTick;
        _game.PlayerDisconnected -= OnPlayerDisconnected;
        foreach (int slot in _sessions.Keys.ToList())
        {
            Close(slot);
        }
    }

    private sealed class Session(ulong ownerSteamId)
    {
        public ulong OwnerSteamId { get; } = ownerSteamId;

        public Stack<Screen> Screens { get; } = new();

        /// <summary>
        /// The keys the player held down on the last tick, to tell when they press one.
        /// </summary>
        public PlayerButtons Buttons { get; set; }

        /// <summary>
        /// The current screen as shown, kept so that it is not rebuilt on every tick.
        /// </summary>
        public string Html { get; set; } = "";
    }

    /// <summary>
    /// A screen of an open menu and its selection.
    /// </summary>
    internal sealed class Screen
    {
        private readonly Func<Menu> _build;

        public Screen(Func<Menu> build)
        {
            _build = build;
            Menu = build();
        }

        public Menu Menu { get; private set; }

        public int Selected { get; private set; }

        /// <summary>
        /// Moves the selection, wrapping around at either end.
        /// </summary>
        public void Move(int delta)
        {
            int count = Menu.Items.Count;
            if (count > 0)
            {
                Selected = ((Selected + delta) % count + count) % count;
            }
        }

        /// <summary>
        /// Builds the screen again, keeping the selection where it still fits.
        /// </summary>
        public void Rebuild()
        {
            Menu = _build();
            Selected = Math.Clamp(Selected, 0, Math.Max(0, Menu.Items.Count - 1));
        }
    }
}
