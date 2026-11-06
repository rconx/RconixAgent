using System.Text.Json;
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

        Assert.Equal("ws://localhost:8080/cs2/cssharp", config.ServerUrl);
        Assert.Equal(60, config.ReportIntervalSeconds);
        Assert.Equal(5, config.ReconnectDelaySeconds);
        Assert.Equal(10, config.ConnectResponseTimeoutSeconds);
        Assert.True(config.RconServerManagementEnabled);
    }

    [Fact]
    public void SettingsAreReadFromTheConfigFile()
    {
        AgentConfig config = Parse(
            """{"AuthToken":"token","ServerUrl":"wss://agent.rconix.gg/cs2/cssharp","ReportIntervalSeconds":30,"ReconnectDelaySeconds":2,"ConnectResponseTimeoutSeconds":3,"RconServerManagementEnabled":false}""");

        Assert.Equal("token", config.AuthToken);
        Assert.Equal("wss://agent.rconix.gg/cs2/cssharp", config.ServerUrl);
        Assert.Equal(30, config.ReportIntervalSeconds);
        Assert.Equal(2, config.ReconnectDelaySeconds);
        Assert.Equal(3, config.ConnectResponseTimeoutSeconds);
        Assert.False(config.RconServerManagementEnabled);
    }

    [Fact]
    public void OnlySettingsThatWereSetAreWrittenToTheConfigFile()
    {
        AgentConfig config = new() { AuthToken = "token", ReportIntervalSeconds = 30, RconServerManagementEnabled = false };

        using JsonDocument json = JsonDocument.Parse(JsonSerializer.Serialize(config));

        Assert.Equal(["AuthToken", "ConfigVersion", "RconServerManagementEnabled", "ReportIntervalSeconds"],
            json.RootElement.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal(30, json.RootElement.GetProperty("ReportIntervalSeconds").GetInt32());
        Assert.False(json.RootElement.GetProperty("RconServerManagementEnabled").GetBoolean());
    }

    [Fact]
    public void RetiredSettingsAreIgnoredAndDroppedFromExistingConfigs()
    {
        AgentConfig config = Parse(
            """{"SendConsoleLogs":true,"AllowRemoteExec":true,"AllowedFileRoot":"/srv/cs2","AuthToken":"token","ReportIntervalSeconds":30}""");

        using JsonDocument json = JsonDocument.Parse(JsonSerializer.Serialize(config));

        Assert.Equal("token", config.AuthToken);
        Assert.Equal(30, config.ReportIntervalSeconds);
        Assert.Equal(["AuthToken", "ConfigVersion", "ReportIntervalSeconds"],
            json.RootElement.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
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
    public void EveryDefaultRoleHasImmunityAndOnlyTheOwnerHasAFlag(string role, uint immunity)
    {
        RolePermissions? permissions = new AgentConfig().GetRolePermissions(role);

        Assert.NotNull(permissions);
        Assert.Equal(immunity, permissions.Immunity);
        Assert.Equal(role == "OWNER" ? ["@css/root"] : [], permissions.Flags);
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

        Assert.Equal(["@css/root"], config.GetRolePermissions("OWNER")!.Flags);
        Assert.Equal(75U, config.GetRolePermissions("ADMIN")!.Immunity);
    }

    private static AgentConfig Parse(string json)
    {
        AgentConfig? config = JsonSerializer.Deserialize<AgentConfig>(json);
        Assert.NotNull(config);
        return config;
    }
}
