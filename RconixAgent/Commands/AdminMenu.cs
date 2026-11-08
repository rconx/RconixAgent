using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;
using RconixAgent.Config;
using RconixAgent.Game;
using RconixAgent.Menus;
using RconixAgent.Services;
using RconixAgent.Utils;
using static CounterStrikeSharp.API.Modules.Utils.ChatColors;
using static RconixAgent.Services.PlayerModerationService;

namespace RconixAgent.Commands;

/// <summary>
/// The admin menu, opened with css_rconix or css_admin from a player's console, or !rconix, !admin, /rconix or /admin
/// in chat. Offers to kick or ban a player, as the admin's permissions allow, with the ban durations and reasons of the
/// config or ones the admin types in chat; the kick or ban itself is left to <see cref="PlayerModerationService"/>,
/// which checks the admin again when it is applied.
/// </summary>
public sealed class AdminMenu
{
    public const string RconixCommand = "css_rconix";
    public const string AdminCommand = "css_admin";

    private const string MenuTitle = "Rconix Admin";

    /// <summary>
    /// A ban duration offered in the menu, or typed by the admin.
    /// </summary>
    /// <param name="Seconds">How long the ban lasts; 0 is permanent.</param>
    internal sealed record BanDuration(string Label, long Seconds);

    private readonly IGameServer _game;
    private readonly PlayerModerationService _moderation;
    private readonly MenuManager _menus;
    private readonly IReadOnlyList<BanDuration> _banDurations;
    private readonly IReadOnlyList<string> _banReasons;

    /// <summary>
    /// Reads the ban durations and reasons of the config, leaving out, with a warning, those that are invalid.
    /// </summary>
    public AdminMenu(IGameServer game, PlayerModerationService moderation, MenuManager menus, AgentConfig config,
        ILogger logger)
    {
        _game = game;
        _moderation = moderation;
        _menus = menus;

        List<BanDuration> durations = [];
        foreach (string text in config.BanDurations)
        {
            if (AdminCommands.TryParseDuration(text.Trim(), out long seconds))
            {
                durations.Add(new BanDuration(DescribeDuration(seconds), seconds));
            }
            else
            {
                logger.LogWarning("Ignoring the ban duration \"{Duration}\" of the config: use e.g. 30m, 12h, 7d, 2w, 1mo, 1d6h or permanent", text);
            }
        }
        _banDurations = durations;

        List<string> reasons = [];
        foreach (string text in config.BanReasons)
        {
            string reason = text.Trim();
            if (reason.Length > 0 && Encoding.UTF8.GetByteCount(reason) <= AdminCommands.MaxBanReasonBytes)
            {
                reasons.Add(reason);
            }
            else
            {
                logger.LogWarning("Ignoring the ban reason \"{Reason}\" of the config: it must be 1 to {MaxBytes} bytes long",
                    text, AdminCommands.MaxBanReasonBytes);
            }
        }
        _banReasons = reasons;
    }

    public void Register()
    {
        _game.RegisterCommand(RconixCommand, "Opens the Rconix admin menu", OnOpen);
        _game.RegisterCommand(AdminCommand, "Opens the Rconix admin menu", OnOpen);
    }

    internal void OnOpen(GameCommand command)
    {
        GamePlayer? caller = command.Caller;
        if (caller == null)
        {
            command.Reply($"{Prefix}{LightRed}The admin menu can only be opened in game.");
            return;
        }

        // The SteamID the client reports can be spoofed until Steam has authorized it
        if (caller.AuthorizedSteamId is not ulong adminSteamId)
        {
            command.Reply($"{Prefix}{LightRed}Your Steam ID has not been verified yet. Try again in a moment.");
            return;
        }

        if (!CanKick(adminSteamId) && !CanBan(adminSteamId))
        {
            command.Reply($"{Prefix}{LightRed}You do not have permission to use this command.");
            return;
        }

        _menus.Open(caller, () => RootMenu(caller.Slot, adminSteamId));
    }

    private Menu RootMenu(int slot, ulong adminSteamId)
    {
        List<MenuItem> items = [];
        if (CanKick(adminSteamId))
        {
            items.Add(new MenuItem("Kick player", () =>
                _menus.Push(slot, () => PlayersMenu(slot, adminSteamId, "Kick player", target => ConfirmKick(slot, adminSteamId, target)))));
        }
        if (CanBan(adminSteamId))
        {
            items.Add(new MenuItem("Ban player", () =>
            {
                Func<Target, Func<Menu>> next = target => ChooseBanDuration(slot, adminSteamId, target);
                _menus.Push(slot, () => PlayersMenu(slot, adminSteamId, "Ban player", next,
                    new MenuItem("Enter Steam ID…", () => _menus.Push(slot, TypeSteamId(slot, adminSteamId, next)))));
            }));
        }
        return new Menu(MenuTitle, items, EmptyText: "You no longer have any admin permissions");
    }

    /// <summary>
    /// Lists the human players the admin may target, by nickname: everyone but themselves and players whose immunity
    /// is higher than theirs.
    /// </summary>
    /// <param name="first">An item shown before the players, if any.</param>
    private Menu PlayersMenu(int slot, ulong adminSteamId, string title, Func<Target, Func<Menu>> next, MenuItem? first = null)
    {
        List<MenuItem> items = first != null ? [first] : [];
        items.AddRange(_game.GetPlayers()
            .Where(player => !player.IsBot)
            .Select(player => new Target(PlayerUtils.ResolveSteamId(player), player.Name))
            .Where(target => target.SteamId != adminSteamId && _game.CanTarget(adminSteamId, target.SteamId))
            .OrderBy(target => target.Label, StringComparer.OrdinalIgnoreCase)
            .Select(target => new MenuItem(target.Label, () => _menus.Push(slot, next(target)))));
        return new Menu($"{MenuTitle} · {title}", items, EmptyText: "No players you can target");
    }

    /// <summary>
    /// Asks for the SteamID64 of the player to target, who need not be on the server.
    /// </summary>
    private Func<Menu> TypeSteamId(int slot, ulong adminSteamId, Func<Target, Func<Menu>> next) => () => new Menu(
        $"{MenuTitle} · Ban player",
        [],
        Subtitle: "Which player? They need not be on the server.",
        EmptyText: "Type their Steam ID in chat, e.g. 76561198000000000",
        TextInput: text =>
        {
            if (!AdminCommands.TryParseSteamId(text, out ulong steamId))
            {
                Reply(slot, $"{Prefix}{LightRed}\"{Gold}{text}{LightRed}\" is not a Steam ID. Type a SteamID64, 17 digits starting with 7656.");
                return;
            }
            if (steamId == adminSteamId)
            {
                Reply(slot, $"{Prefix}{LightRed}You cannot ban yourself.");
                return;
            }
            if (!_game.CanTarget(adminSteamId, steamId))
            {
                Reply(slot, $"{Prefix}{LightRed}You cannot ban {Gold}{steamId}{LightRed}: their immunity is higher than yours.");
                return;
            }

            // The player may be on the server after all, and is then named by their nickname
            _menus.Push(slot, next(new Target(steamId, _game.FindPlayer(steamId)?.Name)));
        });

    private Func<Menu> ConfirmKick(int slot, ulong adminSteamId, Target target) => () => new Menu(
        $"{MenuTitle} · Kick player",
        [
            new MenuItem("Yes, kick", () => Kick(slot, adminSteamId, target)),
            new MenuItem("No, go back", () => _menus.Back(slot))
        ],
        Subtitle: $"Kick {target.Label}?\nSteam ID: {target.SteamId.ToString(CultureInfo.InvariantCulture)}");

    private Func<Menu> ChooseBanDuration(int slot, ulong adminSteamId, Target target) => () =>
    {
        List<MenuItem> items = _banDurations
            .Select(duration => new MenuItem(duration.Label, () =>
                _menus.Push(slot, ChooseBanReason(slot, adminSteamId, target, duration))))
            .ToList();
        items.Add(new MenuItem("Custom duration…", () => _menus.Push(slot, TypeBanDuration(slot, adminSteamId, target))));
        return new Menu($"{MenuTitle} · Ban duration", items, Subtitle: $"Ban {target.Label} for how long?");
    };

    private Func<Menu> TypeBanDuration(int slot, ulong adminSteamId, Target target) => () => new Menu(
        $"{MenuTitle} · Ban duration",
        [],
        Subtitle: $"Ban {target.Label} for how long?",
        EmptyText: "Type it in chat, e.g. 30m, 12h, 7d, 1d6h or permanent",
        TextInput: text =>
        {
            if (!AdminCommands.TryParseDuration(text, out long seconds))
            {
                Reply(slot, $"{Prefix}{LightRed}Invalid duration \"{Gold}{text}{LightRed}\". Type e.g. 30m, 12h, 7d, 2w, 1mo, 1d6h or permanent.");
                return;
            }
            _menus.Push(slot, ChooseBanReason(slot, adminSteamId, target, new BanDuration(DescribeDuration(seconds), seconds)));
        });

    private Func<Menu> ChooseBanReason(int slot, ulong adminSteamId, Target target, BanDuration duration) => () =>
    {
        List<MenuItem> items = _banReasons
            .Select(reason => new MenuItem(reason, () =>
                _menus.Push(slot, ConfirmBan(slot, adminSteamId, target, duration, reason))))
            .ToList();
        items.Add(new MenuItem("Custom reason…", () => _menus.Push(slot, TypeBanReason(slot, adminSteamId, target, duration))));
        items.Add(new MenuItem("No reason", () => _menus.Push(slot, ConfirmBan(slot, adminSteamId, target, duration, null))));
        return new Menu($"{MenuTitle} · Ban reason", items, Subtitle: $"Why is {target.Label} banned?");
    };

    private Func<Menu> TypeBanReason(int slot, ulong adminSteamId, Target target, BanDuration duration) => () => new Menu(
        $"{MenuTitle} · Ban reason",
        [],
        Subtitle: $"Why is {target.Label} banned?",
        EmptyText: "Type the reason in chat",
        TextInput: reason =>
        {
            if (Encoding.UTF8.GetByteCount(reason) > AdminCommands.MaxBanReasonBytes)
            {
                Reply(slot, $"{Prefix}{LightRed}The reason is too long: at most {AdminCommands.MaxBanReasonBytes} bytes are allowed.");
                return;
            }
            _menus.Push(slot, ConfirmBan(slot, adminSteamId, target, duration, reason));
        });

    private Func<Menu> ConfirmBan(int slot, ulong adminSteamId, Target target, BanDuration duration, string? reason) =>
        () => new Menu(
            $"{MenuTitle} · Ban player",
            [
                new MenuItem("Yes, ban", () => Ban(slot, adminSteamId, target, duration.Seconds, reason)),
                new MenuItem("No, go back", () => _menus.Back(slot))
            ],
            Subtitle: $"Ban {target.Label}?\nSteam ID: {target.SteamId.ToString(CultureInfo.InvariantCulture)}{(target.Name == null ? " (not on the server)" : "")}\n" +
                      $"{(duration.Seconds == 0 ? "Permanently" : "For " + duration.Label)} · {reason ?? "No reason"}");

    private void Kick(int slot, ulong adminSteamId, Target target)
    {
        _menus.Close(slot);
        if (!TryGetAdmin(slot, adminSteamId, out GamePlayer? admin))
        {
            return;
        }

        GamePlayer? player = _game.FindPlayer(target.SteamId);
        if (player == null)
        {
            Reply(slot, $"{Prefix}{Gold}{Describe(target.Name, target.SteamId)}{Default} has already left the server.");
            return;
        }

        _ = _moderation.Kick(admin, player, message => Reply(slot, message));
    }

    private void Ban(int slot, ulong adminSteamId, Target target, long durationSeconds, string? reason)
    {
        _menus.Close(slot);
        if (!TryGetAdmin(slot, adminSteamId, out GamePlayer? admin))
        {
            return;
        }

        // A player who left while the admin was choosing is still banned, by their SteamID64
        GamePlayer? player = _game.FindPlayer(target.SteamId);
        _ = player != null
            ? _moderation.Ban(admin, player, durationSeconds, reason, message => Reply(slot, message))
            : _moderation.BanAbsent(admin, target.SteamId, durationSeconds, reason, message => Reply(slot, message));
    }

    /// <summary>
    /// Looks the admin up again when they act, as the menu may have been open for a while.
    /// </summary>
    private bool TryGetAdmin(int slot, ulong adminSteamId, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out GamePlayer? admin)
    {
        admin = _game.FindPlayer(adminSteamId);
        return admin?.Slot == slot;
    }

    /// <summary>
    /// Describes a ban duration in words, such as "1 week 2 days" or "Permanent"; a month is 30 days.
    /// </summary>
    internal static string DescribeDuration(long seconds)
    {
        if (seconds <= 0)
        {
            return "Permanent";
        }

        (string Unit, long Seconds)[] units =
        [
            ("month", 30 * 86400), ("week", 7 * 86400), ("day", 86400), ("hour", 3600), ("minute", 60), ("second", 1)
        ];
        List<string> parts = [];
        foreach ((string unit, long unitSeconds) in units)
        {
            long count = seconds / unitSeconds;
            seconds %= unitSeconds;
            if (count > 0)
            {
                parts.Add(string.Create(CultureInfo.InvariantCulture, $"{count} {unit}{(count == 1 ? "" : "s")}"));
            }
        }
        return string.Join(' ', parts);
    }

    private bool CanKick(ulong steamId) => _game.HasPermission(steamId, KickPermission);

    private bool CanBan(ulong steamId) => _game.HasPermission(steamId, BanPermission);

    private void Reply(int slot, string message) => _game.PrintToChat(slot, message);

    /// <summary>
    /// A player chosen in the menu, remembered by SteamID64 as they may leave before the admin acts.
    /// </summary>
    /// <param name="Name">The nickname, or null for a player who was not on the server when chosen.</param>
    private sealed record Target(ulong SteamId, string? Name)
    {
        /// <summary>
        /// The nickname, or the SteamID64 when it is unknown.
        /// </summary>
        public string Label => Name ?? SteamId.ToString(CultureInfo.InvariantCulture);
    }
}
