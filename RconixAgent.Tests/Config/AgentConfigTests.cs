using System.Text.Json;
using Microsoft.Extensions.Logging;
using RconixAgent.Config;

namespace RconixAgent.Tests.Config;

public sealed class AgentConfigTests
{
    [Fact]
    public void GeneratedConfigContainsOnlyThePlaceholderAuthTokenAndTheConfigVersion()
    {
        AgentConfig config = new();

        using JsonDocument json = JsonDocument.Parse(JsonSerializer.Serialize(config));

        Assert.Equal(["AuthToken", "ConfigVersion"], json.RootElement.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal(AgentConfig.PlaceholderAuthToken, json.RootElement.GetProperty("AuthToken").GetString());
        Assert.False(config.IsAuthTokenConfigured);
    }

    [Fact]
    public void SettingsMissingFromTheConfigFileHaveTheirDefaults()
    {
        AgentConfig config = Parse("""{"AuthToken":"token"}""");

        Assert.Equal("wss://agent.rconix.gg/cs2/cssharp", config.ServerUrl);
        Assert.Equal(60, config.ReportIntervalSeconds);
        Assert.True(config.RconServerManagementEnabled);
        Assert.True(config.LanguageSyncEnabled);
        Assert.Equal(["30m", "1h", "1d", "1w", "1mo", "permanent"], config.BanDurations);
        Assert.Equal(["Cheating", "Griefing", "Toxic behavior", "Spam"], config.BanReasons);
        Assert.Equal(1000, config.BannedPlayersCacheSize);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(50)]
    public void BannedPlayersCacheSizeIsReadFromTheConfigFile(int size)
    {
        AgentConfig config = Parse($$"""{"AuthToken":"token","BannedPlayersCacheSize":{{size}}}""");

        Assert.Equal(size, config.BannedPlayersCacheSize);
        Assert.Empty(config.Validate());
    }

    [Fact]
    public void NegativeBannedPlayersCacheSizeIsAConfigError()
    {
        Assert.Equal(["BannedPlayersCacheSize is -1: it must be 0 (cache disabled) or more"],
            new AgentConfig { AuthToken = "token", BannedPlayersCacheSize = -1 }.Validate());
    }

    [Fact]
    public void BanDurationsAndReasonsAreReadFromTheConfigFile()
    {
        AgentConfig config = Parse("""{"AuthToken":"token","BanDurations":["15m","permanent"],"BanReasons":["Aimbot"]}""");

        Assert.Equal(["15m", "permanent"], config.BanDurations);
        Assert.Equal(["Aimbot"], config.BanReasons);
    }

    [Fact]
    public void SettingsAreReadFromTheConfigFile()
    {
        AgentConfig config = Parse(
            """{"AuthToken":"token","ServerUrl":"wss://fra.agent.rconix.gg/cs2/cssharp","ReportIntervalSeconds":45,"RconServerManagementEnabled":false,"LanguageSyncEnabled":false}""");

        Assert.Equal("token", config.AuthToken);
        Assert.Equal("wss://fra.agent.rconix.gg/cs2/cssharp", config.ServerUrl);
        Assert.Equal(45, config.ReportIntervalSeconds);
        Assert.False(config.RconServerManagementEnabled);
        Assert.False(config.LanguageSyncEnabled);
    }

    [Fact]
    public void OnlySettingsThatWereSetAreWrittenToTheConfigFile()
    {
        AgentConfig config = new() { AuthToken = "token", ReportIntervalSeconds = 45, RconServerManagementEnabled = false };

        using JsonDocument json = JsonDocument.Parse(JsonSerializer.Serialize(config));

        Assert.Equal(["AuthToken", "ConfigVersion", "RconServerManagementEnabled", "ReportIntervalSeconds"],
            json.RootElement.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal(45, json.RootElement.GetProperty("ReportIntervalSeconds").GetInt32());
        Assert.False(json.RootElement.GetProperty("RconServerManagementEnabled").GetBoolean());
    }

    [Fact]
    public void RetiredSettingsAreIgnoredAndDroppedFromExistingConfigs()
    {
        AgentConfig config = Parse(
            """{"SendConsoleLogs":true,"AllowRemoteExec":true,"AllowedFileRoot":"/srv/cs2","AuthToken":"token","ReportIntervalSeconds":45}""");

        using JsonDocument json = JsonDocument.Parse(JsonSerializer.Serialize(config));

        Assert.Equal("token", config.AuthToken);
        Assert.Equal(45, config.ReportIntervalSeconds);
        Assert.Equal(["AuthToken", "ConfigVersion", "ReportIntervalSeconds"],
            json.RootElement.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData(null, LogLevel.Information)]
    [InlineData("Debug", LogLevel.Debug)]
    [InlineData("trace", LogLevel.Trace)]
    [InlineData(" Warning ", LogLevel.Warning)]
    public void LogLevelIsReadFromTheConfigFile(string? logLevel, LogLevel expected)
    {
        AgentConfig config = new() { AuthToken = "token", LogLevelOverride = logLevel };

        Assert.Equal(expected, config.LogLevel);
        Assert.Empty(config.Validate());
    }

    [Theory]
    [InlineData("Verbose")]
    [InlineData("None")]
    [InlineData("1")]
    [InlineData("")]
    public void UnknownLogLevelIsAConfigError(string logLevel)
    {
        AgentConfig config = new() { AuthToken = "token", LogLevelOverride = logLevel };

        Assert.Contains($"LogLevel \"{logLevel}\" is not a log level: use Trace, Debug, Information, Warning, Error, Critical", config.Validate());
    }

    [Theory]
    [InlineData(AgentConfig.PlaceholderAuthToken, false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("7c3f9a2e-token", true)]
    public void AuthTokenIsConfiguredOnlyOnceTheRealTokenIsSet(string authToken, bool configured)
    {
        Assert.Equal(configured, new AgentConfig { AuthToken = authToken }.IsAuthTokenConfigured);
    }

    [Theory]
    [InlineData("OWNER", 100)]
    [InlineData("ADMIN", 75)]
    [InlineData("MODERATOR", 50)]
    [InlineData("VIEWER", 25)]
    public void EveryDefaultRoleHasImmunityAndStaffRolesCanKickAndBan(string role, uint immunity)
    {
        RolePermissions? permissions = new AgentConfig().GetRolePermissions(role);

        Assert.NotNull(permissions);
        Assert.Equal(immunity, permissions.Immunity);
        string[] expectedFlags = role switch
        {
            "OWNER" => ["@css/root", "@css/kick", "@css/ban"],
            "ADMIN" or "MODERATOR" => ["@css/kick", "@css/ban"],
            _ => []
        };
        Assert.Equal(expectedFlags, permissions.Flags);
        Assert.Empty(permissions.Groups);
    }

    [Theory]
    [InlineData("STRANGER")]
    [InlineData("owner")]
    [InlineData("")]
    public void RolesWithoutPermissionsAreUnknown(string role)
    {
        Assert.Null(new AgentConfig().GetRolePermissions(role));
    }

    [Fact]
    public void ConfiguredRolesReplaceTheirDefaultsWhileOtherRolesKeepTheirs()
    {
        AgentConfig config = Parse(
            """{"AuthToken":"token","Roles":{"MODERATOR":{"Flags":["@css/kick","@css/ban"],"Groups":["#css/moderators"],"Immunity":60},"VIEWER":{"Immunity":5},"STREAMER":{"Flags":["@css/chat"]}}}""");

        RolePermissions moderator = config.GetRolePermissions("MODERATOR")!;
        Assert.Equal(["@css/kick", "@css/ban"], moderator.Flags);
        Assert.Equal(["#css/moderators"], moderator.Groups);
        Assert.Equal(60U, moderator.Immunity);

        RolePermissions viewer = config.GetRolePermissions("VIEWER")!;
        Assert.Empty(viewer.Flags);
        Assert.Empty(viewer.Groups);
        Assert.Equal(5U, viewer.Immunity);

        RolePermissions streamer = config.GetRolePermissions("STREAMER")!;
        Assert.Equal(["@css/chat"], streamer.Flags);
        Assert.Equal(0U, streamer.Immunity);

        Assert.Equal(["@css/root", "@css/kick", "@css/ban"], config.GetRolePermissions("OWNER")!.Flags);
        Assert.Equal(75U, config.GetRolePermissions("ADMIN")!.Immunity);
    }

    [Fact]
    public void ConfigWithTheAuthTokenSetAndDefaultsIsValid()
    {
        Assert.Empty(Parse("""{"AuthToken":"token"}""").Validate());
    }

    [Fact]
    public void ConfigWithEverySettingSetIsValid()
    {
        AgentConfig config = Parse(
            """{"AuthToken":"token","ServerUrl":"wss://agent.rconix.gg/cs2/cssharp","ReportIntervalSeconds":0,"Roles":{"MODERATOR":{"Flags":["@css/kick"],"Groups":["#css/moderators"],"Immunity":60}},"BanDurations":[" 1d6h ","permanent"],"BanReasons":["Aimbot"]}""");

        Assert.Empty(config.Validate());
    }

    [Theory]
    [InlineData(AgentConfig.PlaceholderAuthToken)]
    [InlineData("")]
    [InlineData("   ")]
    public void ConfigWithoutTheAuthTokenIsInvalid(string authToken)
    {
        Assert.Equal(["AuthToken is not set: get an auth token for your server at https://rconix.gg"],
            new AgentConfig { AuthToken = authToken }.Validate());
    }

    [Theory]
    [InlineData("")]
    [InlineData("agent.rconix.gg")]
    [InlineData("https://agent.rconix.gg/cs2/cssharp")]
    public void ConfigWithAServerUrlThatIsNotAWebSocketUrlIsInvalid(string serverUrl)
    {
        Assert.Equal([$"ServerUrl \"{serverUrl}\" is not a ws:// or wss:// URL"],
            new AgentConfig { AuthToken = "token", ServerUrl = serverUrl }.Validate());
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    [InlineData(30)]
    public void ConfigWithAReportIntervalOfThirtySecondsOrLessOtherThanZeroIsInvalid(int seconds)
    {
        Assert.Equal([$"ReportIntervalSeconds is {seconds}: it must be 0 (reporting disabled) or more than 30"],
            new AgentConfig { AuthToken = "token", ReportIntervalSeconds = seconds }.Validate());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(31)]
    [InlineData(3600)]
    public void ConfigWithAReportIntervalOfZeroOrAboveThirtySecondsIsValid(int seconds)
    {
        Assert.Empty(new AgentConfig { AuthToken = "token", ReportIntervalSeconds = seconds }.Validate());
    }

    [Fact]
    public void RolesMaySetOnlySomeOfTheirPermissions()
    {
        AgentConfig config = Parse(
            """{"AuthToken":"token","Roles":{"ADMIN":{"Flags":["@css/kick"]},"MODERATOR":{"Groups":["#css/moderators"]},"VIEWER":{"Immunity":5},"STREAMER":{}}}""");

        Assert.Empty(config.Validate());
    }

    [Fact]
    public void ConfigWithInvalidRolesIsInvalid()
    {
        AgentConfig config = Parse(
            """{"AuthToken":"token","Roles":{"ADMIN":{"Flags":["css/kick","@"],"Groups":["css/admins"]},"MODERATOR":null,"VIEWER":{"Flags":null,"Groups":null},"":{}}}""");

        Assert.Equal(
            [
                "Roles.ADMIN.Flags has \"css/kick\": a flag starts with @, e.g. @css/kick",
                "Roles.ADMIN.Flags has \"@\": a flag starts with @, e.g. @css/kick",
                "Roles.ADMIN.Groups has \"css/admins\": a group starts with #, e.g. #css/admin",
                "Roles.MODERATOR has no permissions: remove it to keep the role's default permissions",
                "Roles.VIEWER.Flags must be a list, e.g. [\"@css/kick\"]",
                "Roles.VIEWER.Groups must be a list, e.g. [\"#css/admin\"]",
                "Roles has a role without a name"
            ],
            config.Validate());
    }

    [Fact]
    public void ConfigWithInvalidBanDurationsOrReasonsIsInvalid()
    {
        AgentConfig config = new()
        {
            AuthToken = "token",
            BanDurations = ["forever", " 1d ", "0m"],
            BanReasons = ["  ", new string('é', 65), " Wallhack "]
        };

        Assert.Equal(
            [
                "BanDurations has \"forever\": use e.g. 30m, 12h, 7d, 2w, 1mo, 1d6h or permanent",
                "BanDurations has \"0m\": use e.g. 30m, 12h, 7d, 2w, 1mo, 1d6h or permanent",
                "BanReasons has \"  \": a reason must be 1 to 128 bytes long",
                $"BanReasons has \"{new string('é', 65)}\": a reason must be 1 to 128 bytes long"
            ],
            config.Validate());
    }

    [Fact]
    public void EveryInvalidSettingIsReported()
    {
        AgentConfig config = new() { ServerUrl = "localhost", ReportIntervalSeconds = -5, BanReasons = [""] };

        Assert.Equal(4, config.Validate().Count);
    }

    private static AgentConfig Parse(string json)
    {
        AgentConfig? config = JsonSerializer.Deserialize<AgentConfig>(json);
        Assert.NotNull(config);
        return config;
    }
}
