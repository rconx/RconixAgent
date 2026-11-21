using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;
using RconixAgent.Config;
using RconixAgent.Game;
using RconixAgent.Localization;
using RconixAgent.Menus;
using RconixAgent.Services;
using RconixAgent.Utils;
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

    private readonly IGameServer _game;
    private readonly PlayerModerationService _moderation;
    private readonly MenuManager _menus;
    /// <summary>
    /// The ban durations offered, in seconds; 0 is permanent.
    /// </summary>
    private readonly IReadOnlyList<long> _banDurations;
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

        List<long> durations = [];
        foreach (string text in config.BanDurations)
        {
            if (AdminCommands.TryParseDuration(text.Trim(), out long seconds))
            {
                durations.Add(seconds);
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
            command.Reply(_game.Chat(null, Messages.AdminMenuInGameOnly));
            return;
        }

        // The SteamID the client reports can be spoofed until Steam has authorized it
        if (caller.AuthorizedSteamId is not ulong adminSteamId)
        {
            command.Reply(_game.Chat(caller.Slot, Messages.NotVerified));
            return;
        }

        if (!CanKick(adminSteamId) && !CanBan(adminSteamId))
        {
            command.Reply(_game.Chat(caller.Slot, Messages.NoPermission));
            return;
        }

        _menus.Open(caller, () => RootMenu(caller.Slot, adminSteamId));
    }

    private Menu RootMenu(int slot, ulong adminSteamId)
    {
        List<MenuItem> items = [];
        if (CanKick(adminSteamId))
        {
            items.Add(new MenuItem(Text(slot, Messages.AdminMenuKickPlayer), () =>
                _menus.Push(slot, () => PlayersMenu(slot, adminSteamId, Messages.AdminMenuKickPlayer,
                    target => ConfirmKick(slot, adminSteamId, target)))));
        }
        if (CanBan(adminSteamId))
        {
            items.Add(new MenuItem(Text(slot, Messages.AdminMenuBanPlayer), () =>
            {
                Func<Target, Func<Menu>> next = target => ChooseBanDuration(slot, adminSteamId, target);
                _menus.Push(slot, () => PlayersMenu(slot, adminSteamId, Messages.AdminMenuBanPlayer, next,
                    new MenuItem(Text(slot, Messages.AdminMenuEnterSteamId), () => _menus.Push(slot, TypeSteamId(slot, adminSteamId, next)))));
            }));
        }
        return new Menu(Text(slot, Messages.AdminMenuTitle), items, EmptyText: Text(slot, Messages.AdminMenuNoPermissions));
    }

    /// <summary>
    /// Lists the human players the admin may target, by nickname: everyone but themselves and players whose immunity
    /// is higher than theirs.
    /// </summary>
    /// <param name="sectionKey">The key of the screen's name, shown in the title.</param>
    /// <param name="first">An item shown before the players, if any.</param>
    private Menu PlayersMenu(int slot, ulong adminSteamId, string sectionKey, Func<Target, Func<Menu>> next,
        MenuItem? first = null)
    {
        List<MenuItem> items = first != null ? [first] : [];
        items.AddRange(_game.GetPlayers()
            .Where(player => !player.IsBot)
            .Select(player => new Target(PlayerUtils.ResolveSteamId(player), player.Name))
            .Where(target => target.SteamId != adminSteamId && _game.CanTarget(adminSteamId, target.SteamId))
            .OrderBy(target => target.Label, StringComparer.OrdinalIgnoreCase)
            .Select(target => new MenuItem(target.Label, () => _menus.Push(slot, next(target)))));
        return new Menu(Title(slot, sectionKey), items, EmptyText: Text(slot, Messages.AdminMenuNoTargets));
    }

    /// <summary>
    /// Asks for the SteamID64 of the player to target, who need not be on the server.
    /// </summary>
    private Func<Menu> TypeSteamId(int slot, ulong adminSteamId, Func<Target, Func<Menu>> next) => () => new Menu(
        Title(slot, Messages.AdminMenuBanPlayer),
        [],
        Subtitle: Text(slot, Messages.AdminMenuSteamIdQuestion),
        EmptyText: Text(slot, Messages.AdminMenuSteamIdHint),
        TextInput: text =>
        {
            if (!AdminCommands.TryParseSteamId(text, out ulong steamId))
            {
                Reply(slot, Messages.AdminMenuInvalidSteamId, text);
                return;
            }
            if (steamId == adminSteamId)
            {
                Reply(slot, Messages.BanSelf);
                return;
            }
            if (!_game.CanTarget(adminSteamId, steamId))
            {
                Reply(slot, Messages.BanImmune, steamId.ToString(CultureInfo.InvariantCulture));
                return;
            }

            // The player may be on the server after all, and is then named by their nickname
            _menus.Push(slot, next(new Target(steamId, _game.FindPlayer(steamId)?.Name)));
        });

    private Func<Menu> ConfirmKick(int slot, ulong adminSteamId, Target target) => () => new Menu(
        Title(slot, Messages.AdminMenuKickPlayer),
        [
            new MenuItem(Text(slot, Messages.AdminMenuYesKick), () => Kick(slot, adminSteamId, target)),
            new MenuItem(Text(slot, Messages.AdminMenuGoBack), () => _menus.Back(slot))
        ],
        Subtitle: $"{Text(slot, Messages.AdminMenuConfirmKick, target.Label)}\n" +
                  Text(slot, Messages.AdminMenuSteamId, target.SteamId.ToString(CultureInfo.InvariantCulture)));

    private Func<Menu> ChooseBanDuration(int slot, ulong adminSteamId, Target target) => () =>
    {
        List<MenuItem> items = _banDurations
            .Select(seconds => new MenuItem(_game.DescribeDuration(slot, seconds), () =>
                _menus.Push(slot, ChooseBanReason(slot, adminSteamId, target, seconds))))
            .ToList();
        items.Add(new MenuItem(Text(slot, Messages.AdminMenuCustomDuration), () =>
            _menus.Push(slot, TypeBanDuration(slot, adminSteamId, target))));
        return new Menu(Title(slot, Messages.AdminMenuBanDuration), items,
            Subtitle: Text(slot, Messages.AdminMenuDurationQuestion, target.Label));
    };

    private Func<Menu> TypeBanDuration(int slot, ulong adminSteamId, Target target) => () => new Menu(
        Title(slot, Messages.AdminMenuBanDuration),
        [],
        Subtitle: Text(slot, Messages.AdminMenuDurationQuestion, target.Label),
        EmptyText: Text(slot, Messages.AdminMenuDurationHint),
        TextInput: text =>
        {
            if (!AdminCommands.TryParseDuration(text, out long seconds))
            {
                Reply(slot, Messages.AdminMenuInvalidDuration, text);
                return;
            }
            _menus.Push(slot, ChooseBanReason(slot, adminSteamId, target, seconds));
        });

    /// <param name="durationSeconds">How long the ban lasts; 0 is permanent.</param>
    private Func<Menu> ChooseBanReason(int slot, ulong adminSteamId, Target target, long durationSeconds) => () =>
    {
        List<MenuItem> items = _banReasons
            .Select(reason => new MenuItem(reason, () =>
                _menus.Push(slot, ConfirmBan(slot, adminSteamId, target, durationSeconds, reason))))
            .ToList();
        items.Add(new MenuItem(Text(slot, Messages.AdminMenuCustomReason), () =>
            _menus.Push(slot, TypeBanReason(slot, adminSteamId, target, durationSeconds))));
        items.Add(new MenuItem(Text(slot, Messages.AdminMenuNoReason), () =>
            _menus.Push(slot, ConfirmBan(slot, adminSteamId, target, durationSeconds, null))));
        return new Menu(Title(slot, Messages.AdminMenuBanReason), items,
            Subtitle: Text(slot, Messages.AdminMenuReasonQuestion, target.Label));
    };

    private Func<Menu> TypeBanReason(int slot, ulong adminSteamId, Target target, long durationSeconds) => () => new Menu(
        Title(slot, Messages.AdminMenuBanReason),
        [],
        Subtitle: Text(slot, Messages.AdminMenuReasonQuestion, target.Label),
        EmptyText: Text(slot, Messages.AdminMenuReasonHint),
        TextInput: reason =>
        {
            if (Encoding.UTF8.GetByteCount(reason) > AdminCommands.MaxBanReasonBytes)
            {
                Reply(slot, Messages.ReasonTooLong, AdminCommands.MaxBanReasonBytes);
                return;
            }
            _menus.Push(slot, ConfirmBan(slot, adminSteamId, target, durationSeconds, reason));
        });

    private Func<Menu> ConfirmBan(int slot, ulong adminSteamId, Target target, long durationSeconds, string? reason) =>
        () =>
        {
            string steamId = target.SteamId.ToString(CultureInfo.InvariantCulture);
            string duration = durationSeconds == 0
                ? Text(slot, Messages.AdminMenuPermanently)
                : Text(slot, Messages.AdminMenuFor, _game.DescribeDuration(slot, durationSeconds));
            return new Menu(
                Title(slot, Messages.AdminMenuBanPlayer),
                [
                    new MenuItem(Text(slot, Messages.AdminMenuYesBan), () => Ban(slot, adminSteamId, target, durationSeconds, reason)),
                    new MenuItem(Text(slot, Messages.AdminMenuGoBack), () => _menus.Back(slot))
                ],
                Subtitle: $"{Text(slot, Messages.AdminMenuConfirmBan, target.Label)}\n" +
                          $"{Text(slot, target.Name == null ? Messages.AdminMenuSteamIdAbsent : Messages.AdminMenuSteamId, steamId)}\n" +
                          $"{duration} · {reason ?? Text(slot, Messages.AdminMenuNoReason)}");
        };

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
            Reply(slot, Messages.KickTargetAlreadyLeft, Describe(target.Name, target.SteamId));
            return;
        }

        _ = _moderation.Kick(admin, player, message => Print(slot, message));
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
            ? _moderation.Ban(admin, player, durationSeconds, reason, message => Print(slot, message))
            : _moderation.BanAbsent(admin, target.SteamId, durationSeconds, reason, message => Print(slot, message));
    }

    /// <summary>
    /// Looks the admin up again when they act, as the menu may have been open for a while.
    /// </summary>
    private bool TryGetAdmin(int slot, ulong adminSteamId, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out GamePlayer? admin)
    {
        admin = _game.FindPlayer(adminSteamId);
        return admin?.Slot == slot;
    }

    private bool CanKick(ulong steamId) => _game.HasPermission(steamId, KickPermission);

    private bool CanBan(ulong steamId) => _game.HasPermission(steamId, BanPermission);

    private void Print(int slot, string message) => _game.PrintToChat(slot, message);

    /// <summary>
    /// Tells the admin something in chat, in their language.
    /// </summary>
    private void Reply(int slot, string key, params object[] args) => Print(slot, _game.Chat(slot, key, args));

    /// <summary>
    /// A menu text in the admin's language.
    /// </summary>
    private string Text(int slot, string key, params object[] args) => _game.Localize(slot, key, args);

    /// <summary>
    /// The title of a screen: the name of the menu, then the name of the screen.
    /// </summary>
    private string Title(int slot, string sectionKey) =>
        $"{Text(slot, Messages.AdminMenuTitle)} · {Text(slot, sectionKey)}";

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
