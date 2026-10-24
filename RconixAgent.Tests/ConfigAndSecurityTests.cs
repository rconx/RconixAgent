using System;
using System.IO;
using RconixAgent.Config;
using RconixAgent.Handlers;
using RconixAgent.Services;
using RconixAgent.Protocol;
using RconixAgent.Protocol.Models;
using Xunit;

namespace RconixAgent.Tests;

public class ConfigAndSecurityTests
{
    [Fact]
    public void Test_Default_Config_Values()
    {
        var config = new AgentConfig();
        Assert.Equal("ws://localhost:8080/cs2/cssharp", config.ServerUrl);
        Assert.Equal(60, config.ReportIntervalSeconds);
        Assert.True(config.SendConsoleLogs);
    }

    [Fact]
    public async System.Threading.Tasks.Task Test_ResolveSafePath_Prevents_Directory_Traversal()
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
    public void Test_SteamInf_Parsing()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "steaminf_test_" + Guid.NewGuid().ToString("N"));
        string csgoDir = Path.Combine(tempDir, "csgo");
        Directory.CreateDirectory(csgoDir);

        try
        {
            string steamInfPath = Path.Combine(csgoDir, "steam.inf");
            File.WriteAllText(steamInfPath, "ClientVersion=2000282\nServerVersion=2000282\nPatchVersion=1.40.4.1\nProductName=cs2\nappID=730\n");

            var config = new AgentConfig();
            var collector = new StatsCollector(null!, config, tempDir, new TickTimeTracker(), new NetworkCollector());

            string version = collector.GetCounterStrikeVersion();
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
