using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using RconixAgent.Config;
using RconixAgent.Services;
using Xunit;

namespace RconixAgent.Tests;

public class ConfigAndSecurityTests
{
    private static readonly string[] MemberRoles = ["OWNER", "ADMIN", "MODERATOR", "VIEWER"];
    private static readonly string[] RolesWithoutFlags = ["ADMIN", "MODERATOR", "VIEWER"];

    [Fact]
    public void DefaultConfigValues()
    {
        AgentConfig config = new();
        Assert.Equal("ws://localhost:8080/cs2/cssharp", config.ServerUrl);
        Assert.Equal(60, config.ReportIntervalSeconds);
        Assert.True(config.RconServerManagementEnabled);
    }

    [Fact]
    public void RconServerManagementIsDisabledFromTheConfigFile()
    {
        AgentConfig? config = JsonSerializer.Deserialize<AgentConfig>(
            """{"AuthToken":"existing-token","RconServerManagementEnabled":false}""");
        Assert.NotNull(config);
        Assert.False(config.RconServerManagementEnabled);
    }

    [Fact]
    public void GeneratedConfigContainsOnlyAuthTokenAndVersion()
    {
        AgentConfig config = new();
        using JsonDocument serialized = JsonDocument.Parse(JsonSerializer.Serialize(config));
        Assert.Equal(["AuthToken", "ConfigVersion"],
            serialized.RootElement.EnumerateObject().Select(p => p.Name).Order().ToArray());
        Assert.Equal(AgentConfig.PlaceholderAuthToken, serialized.RootElement.GetProperty("AuthToken").GetString());
        Assert.False(config.IsAuthTokenConfigured);
    }

    [Fact]
    public void RetiredSettingsAreIgnoredInExistingConfigs()
    {
        AgentConfig? config = JsonSerializer.Deserialize<AgentConfig>(
            """{"SendConsoleLogs":true,"AllowRemoteExec":true,"AllowedFileRoot":"/srv/cs2","AuthToken":"existing-token","ReportIntervalSeconds":30}""");
        Assert.NotNull(config);
        Assert.Equal("existing-token", config.AuthToken);
        Assert.Equal(30, config.ReportIntervalSeconds);
        using JsonDocument serialized = JsonDocument.Parse(JsonSerializer.Serialize(config));
        Assert.False(serialized.RootElement.TryGetProperty("SendConsoleLogs", out _));
        Assert.False(serialized.RootElement.TryGetProperty("AllowRemoteExec", out _));
        Assert.False(serialized.RootElement.TryGetProperty("AllowedFileRoot", out _));
    }

    [Fact]
    public void OnlyOwnerGetsRootFlagByDefaultAndEveryRoleHasImmunity()
    {
        AgentConfig config = new();
        Assert.Equal(["@css/root"], config.GetRolePermissions("OWNER")!.Flags);
        Assert.Equal([100U, 75U, 50U, 25U],
            MemberRoles.Select(role => config.GetRolePermissions(role)!.Immunity));
        Assert.All(RolesWithoutFlags, role =>
        {
            Assert.Empty(config.GetRolePermissions(role)!.Flags);
            Assert.Empty(config.GetRolePermissions(role)!.Groups);
        });
        Assert.Null(config.GetRolePermissions("STRANGER"));
    }

    [Fact]
    public void ConfiguredRoleReplacesItsDefaultWhileOtherRolesKeepTheirs()
    {
        AgentConfig? config = JsonSerializer.Deserialize<AgentConfig>(
            """{"AuthToken":"existing-token","Roles":{"MODERATOR":{"Flags":["@css/kick","@css/ban"],"Groups":["#css/moderators"],"Immunity":60}}}""");
        Assert.NotNull(config);
        RolePermissions moderator = config.GetRolePermissions("MODERATOR")!;
        Assert.Equal(["@css/kick", "@css/ban"], moderator.Flags);
        Assert.Equal(["#css/moderators"], moderator.Groups);
        Assert.Equal(60U, moderator.Immunity);
        Assert.Equal(["@css/root"], config.GetRolePermissions("OWNER")!.Flags);
    }

    [Fact]
    public void ParsesSteamInf()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "steaminf_test_" + Guid.NewGuid().ToString("N"));
        string csgoDir = Path.Combine(tempDir, "csgo");
        Directory.CreateDirectory(csgoDir);

        try
        {
            string steamInfPath = Path.Combine(csgoDir, "steam.inf");
            File.WriteAllText(steamInfPath, "ClientVersion=2000282\nServerVersion=2000282\nPatchVersion=1.40.4.1\nProductName=cs2\nappID=730\n");

            AgentConfig config = new();
            StatsCollector collector = new(null!, config, tempDir, new TickTimeTracker(), new NetworkCollector());

            string? version = collector.GetCounterStrikeVersion();
            Assert.Equal("1.40.4.1", version);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, true);
            }
        }
    }
}
