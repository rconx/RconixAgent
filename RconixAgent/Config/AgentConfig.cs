using System.Text;
using System.Text.Json.Serialization;
using CounterStrikeSharp.API.Core;
using Microsoft.Extensions.Logging;
using RconixAgent.Commands;

namespace RconixAgent.Config;

/// <summary>
/// Only <see cref="AuthToken"/> is written to the generated config file; the remaining settings are optional overrides
/// that fall back to their defaults when absent from the file.
/// </summary>
public class AgentConfig : BasePluginConfig
{
    public const string PlaceholderAuthToken = "CHANGE_ME_AGENT_AUTH_TOKEN";

    private static readonly Dictionary<string, RolePermissions> DefaultRoles = new(StringComparer.Ordinal)
    {
        ["OWNER"] = new RolePermissions { Flags = ["@css/root", "@css/kick", "@css/ban"], Immunity = 100 },
        ["ADMIN"] = new RolePermissions { Flags = ["@css/kick", "@css/ban"], Immunity = 75 },
        ["MODERATOR"] = new RolePermissions { Flags = ["@css/kick", "@css/ban"], Immunity = 50 },
        ["VIEWER"] = new RolePermissions { Immunity = 25 }
    };

    /// <summary>
    /// The report interval must be above this, unless it is 0, which disables periodic reporting.
    /// </summary>
    public const int MinReportIntervalSecondsExclusive = 30;

    private static readonly IReadOnlyList<string> DefaultBanDurations = ["30m", "1h", "1d", "1w", "1mo", "permanent"];

    private static readonly IReadOnlyList<string> DefaultBanReasons = ["Cheating", "Griefing", "Toxic behavior", "Spam"];

    private static readonly LogLevel[] LogLevels =
        [LogLevel.Trace, LogLevel.Debug, LogLevel.Information, LogLevel.Warning, LogLevel.Error, LogLevel.Critical];

    [JsonPropertyName("AuthToken")]
    public string AuthToken { get; set; } = PlaceholderAuthToken;

    [JsonPropertyName("ServerUrl")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ServerUrlOverride { get; set; }

    [JsonPropertyName("ReportIntervalSeconds")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ReportIntervalSecondsOverride { get; set; }

    /// <summary>
    /// Lets the panel read and change rcon_password; the agent then reports it and accepts SET_RCON_PASSWORD.
    /// </summary>
    [JsonPropertyName("RconServerManagementEnabled")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? RconServerManagementEnabledOverride { get; set; }

    /// <summary>
    /// Sets the in-game language of project members to the one they have chosen on Rconix when they are granted their
    /// role; off keeps the language they chose with css_lang or the server language.
    /// </summary>
    [JsonPropertyName("LanguageSyncEnabled")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? LanguageSyncEnabledOverride { get; set; }

    /// <summary>
    /// Permissions granted to project members by role name; a role missing here keeps its default permissions.
    /// </summary>
    [JsonPropertyName("Roles")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyDictionary<string, RolePermissions>? RolesOverride { get; set; }

    /// <summary>
    /// The ban durations the admin menu offers, written as for css_ban, e.g. 30m, 1d6h or permanent.
    /// </summary>
    [JsonPropertyName("BanDurations")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? BanDurationsOverride { get; set; }

    /// <summary>
    /// The ban reasons the admin menu offers.
    /// </summary>
    [JsonPropertyName("BanReasons")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? BanReasonsOverride { get; set; }

    /// <summary>
    /// The least severe messages the agent logs: Trace, Debug, Information, Warning, Error or Critical. Debug adds the
    /// details worth reporting along with a problem, such as the stack traces of expected failures.
    /// </summary>
    [JsonPropertyName("LogLevel")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LogLevelOverride { get; set; }

    /// <summary>
    /// The most bans the agent remembers, to kick a banned player who joins again right away, without asking Rconix;
    /// 0 disables this. Each ban is remembered for at most 5 minutes.
    /// </summary>
    [JsonPropertyName("BannedPlayersCacheSize")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? BannedPlayersCacheSizeOverride { get; set; }

    [JsonIgnore]
    public string ServerUrl
    {
        get => ServerUrlOverride ?? "wss://agent.rconix.gg/cs2/cssharp";
        set => ServerUrlOverride = value;
    }

    [JsonIgnore]
    public int ReportIntervalSeconds
    {
        get => ReportIntervalSecondsOverride ?? 60;
        set => ReportIntervalSecondsOverride = value;
    }

    [JsonIgnore]
    public bool RconServerManagementEnabled
    {
        get => RconServerManagementEnabledOverride ?? true;
        set => RconServerManagementEnabledOverride = value;
    }

    [JsonIgnore]
    public bool LanguageSyncEnabled
    {
        get => LanguageSyncEnabledOverride ?? true;
        set => LanguageSyncEnabledOverride = value;
    }

    [JsonIgnore]
    public IReadOnlyList<string> BanDurations
    {
        get => BanDurationsOverride ?? DefaultBanDurations;
        set => BanDurationsOverride = value;
    }

    [JsonIgnore]
    public IReadOnlyList<string> BanReasons
    {
        get => BanReasonsOverride ?? DefaultBanReasons;
        set => BanReasonsOverride = value;
    }

    [JsonIgnore]
    public int BannedPlayersCacheSize
    {
        get => BannedPlayersCacheSizeOverride ?? 1000;
        set => BannedPlayersCacheSizeOverride = value;
    }

    /// <summary>
    /// The configured log level; Information when the config does not set a valid one.
    /// </summary>
    [JsonIgnore]
    public LogLevel LogLevel => TryParseLogLevel(LogLevelOverride, out LogLevel level) ? level : LogLevel.Information;

    private static bool TryParseLogLevel(string? text, out LogLevel level)
    {
        level = LogLevels.FirstOrDefault(candidate => string.Equals(candidate.ToString(), text?.Trim(), StringComparison.OrdinalIgnoreCase), LogLevel.None);
        return level != LogLevel.None;
    }

    public RolePermissions? GetRolePermissions(string role)
    {
        if (RolesOverride != null && RolesOverride.TryGetValue(role, out RolePermissions? configured))
        {
            return configured;
        }
        return DefaultRoles.GetValueOrDefault(role);
    }

    [JsonIgnore]
    public bool IsAuthTokenConfigured =>
        !string.IsNullOrWhiteSpace(AuthToken) && !string.Equals(AuthToken, PlaceholderAuthToken, StringComparison.Ordinal);

    /// <summary>
    /// Describes every invalid setting; the agent starts only with a config that has none.
    /// </summary>
    public IReadOnlyList<string> Validate()
    {
        List<string> errors = [];

        if (!IsAuthTokenConfigured)
        {
            errors.Add("AuthToken is not set: get an auth token for your server at https://rconix.gg");
        }

        if (!Uri.TryCreate(ServerUrl, UriKind.Absolute, out Uri? serverUri) || (!string.Equals(serverUri.Scheme, Uri.UriSchemeWs, StringComparison.Ordinal) && !string.Equals(serverUri.Scheme, Uri.UriSchemeWss, StringComparison.Ordinal)))
        {
            errors.Add($"ServerUrl \"{ServerUrl}\" is not a ws:// or wss:// URL");
        }

        if (ReportIntervalSeconds != 0 && ReportIntervalSeconds <= MinReportIntervalSecondsExclusive)
        {
            errors.Add($"ReportIntervalSeconds is {ReportIntervalSeconds}: it must be 0 (reporting disabled) or more than {MinReportIntervalSecondsExclusive}");
        }

        if (BannedPlayersCacheSize < 0)
        {
            errors.Add($"BannedPlayersCacheSize is {BannedPlayersCacheSize}: it must be 0 (cache disabled) or more");
        }

        if (LogLevelOverride != null && !TryParseLogLevel(LogLevelOverride, out _))
        {
            errors.Add($"LogLevel \"{LogLevelOverride}\" is not a log level: use {string.Join(", ", LogLevels)}");
        }

        foreach ((string role, RolePermissions? permissions) in RolesOverride ?? new Dictionary<string, RolePermissions>(StringComparer.Ordinal))
        {
            ValidateRole(role, permissions, errors);
        }

        foreach (string? duration in BanDurations)
        {
            if (duration == null || !AdminCommands.TryParseDuration(duration.Trim(), out _))
            {
                errors.Add($"BanDurations has \"{duration}\": use e.g. 30m, 12h, 7d, 2w, 1mo, 1d6h or permanent");
            }
        }

        foreach (string? reason in BanReasons)
        {
            string trimmed = reason?.Trim() ?? "";
            if (trimmed.Length == 0 || Encoding.UTF8.GetByteCount(trimmed) > AdminCommands.MaxBanReasonBytes)
            {
                errors.Add($"BanReasons has \"{reason}\": a reason must be 1 to {AdminCommands.MaxBanReasonBytes} bytes long");
            }
        }

        return errors;
    }

    private static void ValidateRole(string role, RolePermissions? permissions, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(role))
        {
            errors.Add("Roles has a role without a name");
        }
        if (permissions == null)
        {
            errors.Add($"Roles.{role} has no permissions: remove it to keep the role's default permissions");
            return;
        }

        // System.Text.Json leaves the lists null when the config file sets them to null
        if (permissions.Flags == null)
        {
            errors.Add($"Roles.{role}.Flags must be a list, e.g. [\"@css/kick\"]");
        }
        else
        {
            foreach (string? flag in permissions.Flags.Where(flag => flag == null || flag.Length < 2 || flag[0] != '@'))
            {
                errors.Add($"Roles.{role}.Flags has \"{flag}\": a flag starts with @, e.g. @css/kick");
            }
        }

        if (permissions.Groups == null)
        {
            errors.Add($"Roles.{role}.Groups must be a list, e.g. [\"#css/admin\"]");
        }
        else
        {
            foreach (string? group in permissions.Groups.Where(group => group == null || group.Length < 2 || group[0] != '#'))
            {
                errors.Add($"Roles.{role}.Groups has \"{group}\": a group starts with #, e.g. #css/admin");
            }
        }
    }
}
