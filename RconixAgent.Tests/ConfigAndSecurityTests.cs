using System;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using RconixAgent.Config;
using RconixAgent.Protocol;
using RconixAgent.Protocol.Models;
using RconixAgent.Services;
using Xunit;

namespace RconixAgent.Tests;

public class ConfigAndSecurityTests
{
    [Fact]
    public void DefaultConfigValues()
    {
        AgentConfig config = new();
        Assert.Equal("ws://localhost:8080/cs2/cssharp", config.ServerUrl);
        Assert.Equal(60, config.ReportIntervalSeconds);
    }

    [Fact]
    public void RetiredSettingsAreIgnoredInExistingConfigs()
    {
        AgentConfig? config = JsonSerializer.Deserialize<AgentConfig>(
            """{"SendConsoleLogs":true,"AllowRemoteExec":true,"AuthToken":"existing-token","ReportIntervalSeconds":30}""");
        Assert.NotNull(config);
        Assert.Equal("existing-token", config.AuthToken);
        Assert.Equal(30, config.ReportIntervalSeconds);
        using JsonDocument serialized = JsonDocument.Parse(JsonSerializer.Serialize(config));
        Assert.False(serialized.RootElement.TryGetProperty("SendConsoleLogs", out _));
        Assert.False(serialized.RootElement.TryGetProperty("AllowRemoteExec", out _));
    }

    [Fact]
    public async Task FileRequestsPreventDirectoryTraversal()
    {
        string baseDir = Path.Combine(Path.GetTempPath(), "rconix-security-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(baseDir);
        try
        {
            Directory.CreateDirectory(Path.Combine(baseDir, "csgo", "cfg"));
            await File.WriteAllTextAsync(Path.Combine(baseDir, "csgo", "cfg", "server.cfg"), "safe");
            using AgentConnection agent = await AgentConnection.OpenAsync(
                new AgentConfig { AllowedFileRoot = baseDir }, baseDir);
            AgentMessage safe = await agent.RequestAsync(MessageType.ReadFile,
                new ReadFileRequest { Path = "csgo/cfg/server.cfg" });
            Assert.Equal(MessageType.ReadFile, safe.Type);
            foreach (string path in new[] { "../../../etc/passwd", "..\\..\\windows\\system32" })
            {
                AgentMessage denied = await agent.RequestAsync(MessageType.ReadFile,
                    new ReadFileRequest { Path = path });
                Assert.Equal(MessageType.ReadFileError, denied.Type);
                Assert.Contains("Access denied", denied.GetPayloadAsJson<ReadFileErrorResponse>()!.Message);
            }
        }
        finally
        {
            Directory.Delete(baseDir, recursive: true);
        }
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
