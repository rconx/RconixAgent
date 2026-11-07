using System.Globalization;
using System.Text;
using RconixAgent.Game;
using RconixAgent.Services;
using RconixAgent.Utils;
using static CounterStrikeSharp.API.Modules.Utils.ChatColors;
using static RconixAgent.Services.PlayerModerationService;

namespace RconixAgent.Commands;

/// <summary>
/// The css_kick and css_ban admin commands, issued from a console, or in chat as !kick and !ban (shown to everyone)
/// or /kick and /ban (shown to no one). Runs on the main game thread; the kick or ban itself is left to
/// <see cref="PlayerModerationService"/>.
/// </summary>
public sealed class AdminCommands
{
    public const string KickCommand = "css_kick";
    public const string BanCommand = "css_ban";

    private const string KickName = "kick";
    private const string BanName = "ban";
    private const string ChatTrigger = "!";
    private const string KickArguments = "<nickname|steamid64>";
    private const string BanArguments =
        "<nickname|steamid64> <duration|permanent> [reason]. Duration: e.g. 30m, 12h, 7d, 2w, 1mo or 1d6h";

    /// <summary>
    /// The longest ban reason the agent server accepts, in UTF-8 bytes once trimmed.
    /// </summary>
    public const int MaxBanReasonBytes = 128;

    /// <summary>
    /// The fewest characters that match part of a nickname; a shorter query must match a whole nickname.
    /// </summary>
    public const int MinPartialNicknameLength = 3;

    private const string PermanentDuration = "permanent";
    private const long SecondsPerMonth = 30 * 86400;

    /// <summary>
    /// The SteamID64 that individual Steam accounts are numbered from, by their 32-bit account ID.
    /// </summary>
    private const ulong IndividualAccountBase = 76561197960265728;

    private readonly IGameServer _game;
    private readonly PlayerModerationService _moderation;

    public AdminCommands(IGameServer game, PlayerModerationService moderation)
    {
        _game = game;
        _moderation = moderation;
    }

    public void Register()
    {
        _game.RegisterCommand(KickCommand, "Kicks a player from the server", command => _ = OnKick(command));
        _game.RegisterCommand(BanCommand, "Bans a player from the server", command => _ = OnBan(command));
    }

    /// <returns>The task of the kick, for tests; a completed task if the command was rejected.</returns>
    internal Task OnKick(GameCommand command)
    {
        if (!_moderation.CheckPermission(command.Caller, PlayerModerationService.KickPermission, command.Reply))
        {
            return Task.CompletedTask;
        }

        // The whole argument string is the target, so that nicknames with spaces need no quotes
        string query = Unquote(command.ArgString.Trim());
        if (query.Length == 0)
        {
            command.Reply(Usage(command, KickName, KickArguments));
            return Task.CompletedTask;
        }

        GamePlayer? target = FindTarget(query, command.Reply, out _);
        return target == null ? Task.CompletedTask : _moderation.Kick(command.Caller, target, command.Reply);
    }

    /// <returns>The task of the ban, for tests; a completed task if the command was rejected.</returns>
    internal Task OnBan(GameCommand command)
    {
        if (!_moderation.CheckPermission(command.Caller, PlayerModerationService.BanPermission, command.Reply))
        {
            return Task.CompletedTask;
        }

        string rest = command.ArgString;
        string? query = NextToken(ref rest);
        string? durationText = NextToken(ref rest);
        if (string.IsNullOrEmpty(query) || durationText == null)
        {
            command.Reply(Usage(command, BanName, BanArguments));
            return Task.CompletedTask;
        }

        if (!TryParseDuration(durationText, out long durationSeconds))
        {
            command.Reply($"{Prefix}{LightRed}Invalid duration \"{Gold}{durationText}{LightRed}\". {Default}{UsageText(command, BanName, BanArguments)}");
            return Task.CompletedTask;
        }

        string reason = rest.Trim();
        if (Encoding.UTF8.GetByteCount(reason) > MaxBanReasonBytes)
        {
            command.Reply($"{Prefix}{LightRed}The reason is too long: at most {MaxBanReasonBytes} bytes are allowed.");
            return Task.CompletedTask;
        }

        // A player who is not on the server can still be banned by their SteamID64
        GamePlayer? target = FindTarget(query, command.Reply, out ulong absentSteamId, allowAbsentSteamId: true);
        if (target != null)
        {
            return _moderation.Ban(command.Caller, target, durationSeconds, reason, command.Reply);
        }
        return absentSteamId != 0
            ? _moderation.BanAbsent(command.Caller, absentSteamId, durationSeconds, reason, command.Reply)
            : Task.CompletedTask;
    }

    /// <summary>
    /// Finds the one human player matching the query: by SteamID64, then by exact nickname, then by part of the
    /// nickname (at least <see cref="MinPartialNicknameLength"/> characters), ignoring case. Tells the caller when no
    /// player, or more than one, matches, unless the query is a SteamID64 that may name a player who is absent.
    /// </summary>
    /// <param name="absentSteamId">The SteamID64 the query names when it matches no player, if
    /// <paramref name="allowAbsentSteamId"/>; otherwise 0, and the caller has been told.</param>
    private GamePlayer? FindTarget(string query, Action<string> reply, out ulong absentSteamId,
        bool allowAbsentSteamId = false)
    {
        absentSteamId = 0;
        List<GamePlayer> players = _game.GetPlayers().Where(player => !player.IsBot).ToList();

        bool isSteamId = TryParseSteamId(query, out ulong steamId);
        if (isSteamId)
        {
            GamePlayer? bySteamId = players.Find(player => PlayerUtils.ResolveSteamId(player) == steamId);
            if (bySteamId != null)
            {
                return bySteamId;
            }
        }

        List<GamePlayer> matches = players
            .Where(player => string.Equals(player.Name, query, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (matches.Count == 0)
        {
            // A short query matches too many nicknames by accident; a short nickname is still found by its exact name
            if (new StringInfo(query).LengthInTextElements < MinPartialNicknameLength)
            {
                reply($"{Prefix}{LightRed}No player is named \"{Gold}{query}{LightRed}\". To match part of a nickname, " +
                      $"type at least {MinPartialNicknameLength} characters, or use the Steam ID.");
                return null;
            }

            matches = players
                .Where(player => player.Name.Contains(query, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        // A SteamID64 that matches no player, not even by nickname, names a player who is not on the server
        if (matches.Count == 0 && allowAbsentSteamId && isSteamId)
        {
            absentSteamId = steamId;
            return null;
        }

        switch (matches.Count)
        {
            case 1:
                return matches[0];
            case 0:
                reply($"{Prefix}{LightRed}No player matches \"{Gold}{query}{LightRed}\".");
                return null;
            default:
                string names = string.Join($"{LightRed}, ", matches.Select(player => $"{Gold}{Describe(player)}"));
                reply($"{Prefix}{LightRed}Several players match \"{Gold}{query}{LightRed}\": {names}{LightRed}. Use a longer nickname or a Steam ID.");
                return null;
        }
    }

    /// <summary>
    /// Parses the SteamID64 of an individual Steam account: 17 digits, above the base of individual accounts.
    /// </summary>
    internal static bool TryParseSteamId(string text, out ulong steamId)
    {
        return ulong.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out steamId) &&
               text.Length == 17 &&
               steamId > IndividualAccountBase &&
               steamId - IndividualAccountBase <= uint.MaxValue;
    }

    /// <summary>
    /// Parses a ban duration: "permanent", which is 0, or one or more numbers each followed by a unit, s, m, h, d, w or
    /// mo (30 days), such as 30m, 1mo or 1d6h. A duration of no time is invalid, as a permanent ban is asked for explicitly.
    /// </summary>
    internal static bool TryParseDuration(string text, out long seconds)
    {
        seconds = 0;
        if (string.Equals(text, PermanentDuration, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        int index = 0;
        long total = 0;
        try
        {
            while (index < text.Length)
            {
                int start = index;
                while (index < text.Length && char.IsAsciiDigit(text[index]))
                {
                    index++;
                }
                if (index == start || index == text.Length ||
                    !long.TryParse(text.AsSpan(start, index - start), NumberStyles.None, CultureInfo.InvariantCulture, out long value))
                {
                    return false;
                }

                if (index + 1 < text.Length && text.AsSpan(index, 2).Equals("mo", StringComparison.OrdinalIgnoreCase))
                {
                    index += 2;
                    total = checked(total + checked(value * SecondsPerMonth));
                    continue;
                }

                long unit = char.ToLowerInvariant(text[index]) switch
                {
                    's' => 1,
                    'm' => 60,
                    'h' => 3600,
                    'd' => 86400,
                    'w' => 604800,
                    _ => 0
                };
                if (unit == 0)
                {
                    return false;
                }
                index++;
                total = checked(total + checked(value * unit));
            }
        }
        catch (OverflowException)
        {
            return false;
        }

        seconds = total;
        return total > 0;
    }

    /// <summary>
    /// Takes the next whitespace-separated token off the text, which may be enclosed in double quotes.
    /// </summary>
    internal static string? NextToken(ref string text)
    {
        string trimmed = text.TrimStart();
        if (trimmed.Length == 0)
        {
            text = trimmed;
            return null;
        }

        int end;
        string token;
        if (trimmed[0] == '"')
        {
            end = trimmed.IndexOf('"', 1);
            if (end < 0)
            {
                end = trimmed.Length;
            }
            token = trimmed[1..end];
            end = Math.Min(end + 1, trimmed.Length);
        }
        else
        {
            end = 0;
            while (end < trimmed.Length && !char.IsWhiteSpace(trimmed[end]))
            {
                end++;
            }
            token = trimmed[..end];
        }

        text = trimmed[end..];
        return token;
    }

    private static string Usage(GameCommand command, string name, string arguments) =>
        Prefix + UsageText(command, name, arguments);

    /// <summary>
    /// How to use the command, naming it as the caller issued it.
    /// </summary>
    private static string UsageText(GameCommand command, string name, string arguments) =>
        $"Usage: {(command.IsChat ? ChatTrigger : "css_")}{name} {arguments}";

    private static string Unquote(string text) =>
        text.Length >= 2 && text[0] == '"' && text[^1] == '"' ? text[1..^1] : text;
}
