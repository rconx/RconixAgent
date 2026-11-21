namespace RconixAgent.Localization;

/// <summary>
/// The keys of the messages shown to players and the server console, translated in the lang/&lt;language&gt;.json files
/// embedded in the plugin (see <see cref="Translations"/>). Every key must be in lang/en.json, which is used for the
/// languages that have no file and for the keys a file lacks. Chat messages may contain color tags such as {green};
/// menu texts are plain.
/// </summary>
public static class Messages
{
    // Shared by the commands, the menu and the moderation service
    public const string NotVerified = "error.not_verified";
    public const string NoPermission = "error.no_permission";
    public const string ReasonTooLong = "error.reason_too_long";

    // Commands
    public const string Usage = "command.usage";
    public const string KickArguments = "command.kick.arguments";
    public const string BanArguments = "command.ban.arguments";
    public const string InvalidDurationUsage = "command.ban.invalid_duration";
    public const string NoPlayerNamed = "command.target.no_player_named";
    public const string NoPlayerMatches = "command.target.no_player_matches";
    public const string SeveralPlayersMatch = "command.target.several_players_match";

    // Kicks
    public const string KickBot = "kick.bot";
    public const string KickSelf = "kick.self";
    public const string KickImmune = "kick.immune";
    public const string KickInvalidResponse = "kick.invalid_response";
    public const string KickRefused = "kick.refused";
    public const string KickNotConnected = "kick.not_connected";
    public const string KickTimeout = "kick.timeout";
    public const string KickFailed = "kick.failed";
    public const string Kicked = "kick.done";
    public const string KickTargetLeft = "kick.target_left";
    public const string KickTargetAlreadyLeft = "kick.target_already_left";

    // Bans
    public const string BanBot = "ban.bot";
    public const string BanSelf = "ban.self";
    public const string BanImmune = "ban.immune";
    public const string BanInvalidResponse = "ban.invalid_response";
    public const string BanAlreadyBanned = "ban.already_banned";
    public const string BanReasonTooLong = "ban.reason_too_long";
    public const string BanInvalidDuration = "ban.invalid_duration";
    public const string BanRefused = "ban.refused";
    public const string BanNotConnected = "ban.not_connected";
    public const string BanTimeout = "ban.timeout";
    public const string BanFailed = "ban.failed";
    public const string Banned = "ban.done";
    public const string BannedPermanently = "ban.done_permanently";
    public const string BannedAfterLeaving = "ban.done_after_leaving";
    public const string BannedPermanentlyAfterLeaving = "ban.done_permanently_after_leaving";

    // Center menus
    public const string MenuKeys = "menu.keys";
    public const string MenuTextKeys = "menu.keys_text_input";
    public const string MenuEmpty = "menu.empty";

    // Admin menu
    public const string AdminMenuInGameOnly = "admin_menu.in_game_only";
    public const string AdminMenuTitle = "admin_menu.title";
    public const string AdminMenuNoPermissions = "admin_menu.no_permissions";
    public const string AdminMenuKickPlayer = "admin_menu.kick_player";
    public const string AdminMenuBanPlayer = "admin_menu.ban_player";
    public const string AdminMenuBanDuration = "admin_menu.ban_duration";
    public const string AdminMenuBanReason = "admin_menu.ban_reason";
    public const string AdminMenuNoTargets = "admin_menu.no_targets";
    public const string AdminMenuEnterSteamId = "admin_menu.enter_steam_id";
    public const string AdminMenuSteamIdQuestion = "admin_menu.steam_id_question";
    public const string AdminMenuSteamIdHint = "admin_menu.steam_id_hint";
    public const string AdminMenuInvalidSteamId = "admin_menu.invalid_steam_id";
    public const string AdminMenuConfirmKick = "admin_menu.confirm_kick";
    public const string AdminMenuConfirmBan = "admin_menu.confirm_ban";
    public const string AdminMenuSteamId = "admin_menu.steam_id";
    public const string AdminMenuSteamIdAbsent = "admin_menu.steam_id_absent";
    public const string AdminMenuYesKick = "admin_menu.yes_kick";
    public const string AdminMenuYesBan = "admin_menu.yes_ban";
    public const string AdminMenuGoBack = "admin_menu.go_back";
    public const string AdminMenuDurationQuestion = "admin_menu.duration_question";
    public const string AdminMenuCustomDuration = "admin_menu.custom_duration";
    public const string AdminMenuDurationHint = "admin_menu.duration_hint";
    public const string AdminMenuInvalidDuration = "admin_menu.invalid_duration";
    public const string AdminMenuReasonQuestion = "admin_menu.reason_question";
    public const string AdminMenuCustomReason = "admin_menu.custom_reason";
    public const string AdminMenuNoReason = "admin_menu.no_reason";
    public const string AdminMenuReasonHint = "admin_menu.reason_hint";
    public const string AdminMenuPermanently = "admin_menu.permanently";
    public const string AdminMenuFor = "admin_menu.for";

    // Durations in words, as in the admin menu; each is a plural key (see PluralKeys)
    public const string DurationPermanent = "duration.permanent";
    public const string DurationMonths = "duration.months";
    public const string DurationWeeks = "duration.weeks";
    public const string DurationDays = "duration.days";
    public const string DurationHours = "duration.hours";
    public const string DurationMinutes = "duration.minutes";
    public const string DurationSeconds = "duration.seconds";

    // Durations in short, as in chat replies
    public const string ShortMonths = "duration.short.months";
    public const string ShortDays = "duration.short.days";
    public const string ShortHours = "duration.short.hours";
    public const string ShortMinutes = "duration.short.minutes";
    public const string ShortSeconds = "duration.short.seconds";

    /// <summary>
    /// The keys translated per plural form: lang files hold them as &lt;key&gt;.one, &lt;key&gt;.few, &lt;key&gt;.many and
    /// &lt;key&gt;.other, as the language needs (see LocalizationExtensions.PluralCategory); a missing form falls back to
    /// &lt;key&gt;.other.
    /// </summary>
    public static readonly IReadOnlyList<string> PluralKeys =
    [
        DurationMonths, DurationWeeks, DurationDays, DurationHours, DurationMinutes, DurationSeconds
    ];
}
