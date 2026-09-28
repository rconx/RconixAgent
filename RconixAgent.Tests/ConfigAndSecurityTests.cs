using System;
using System.IO;
using RconixAgent.Config;
using RconixAgent.Handlers;
using RconixAgent.Services;
using Xunit;

namespace RconixAgent.Tests;

public class ConfigAndSecurityTests
{
    [Theory]
    [InlineData("http://localhost:8080/cs2/cssharp", "ws://localhost:8080/cs2/cssharp")]
    [InlineData("https://panel.example.com/cs2/cssharp", "wss://panel.example.com/cs2/cssharp")]
    [InlineData("ws://127.0.0.1:9000/agent", "ws://127.0.0.1:9000/agent")]
    [InlineData("wss://secure.example.com/ws", "wss://secure.example.com/ws")]
    [InlineData("", "ws://localhost:8080/cs2/cssharp")]
    public void Test_NormalizeWebSocketUri(string input, string expected)
    {
        var uri = AgentWebSocketClient.NormalizeWebSocketUri(input);
        Assert.Equal(expected, uri.ToString());
    }

    [Fact]
    public void Test_Default_Config_Values()
    {
        var config = new AgentConfig();
        Assert.Equal("http://localhost:8080/cs2/cssharp", config.ServerUrl);
        Assert.Equal(60, config.ReportIntervalSeconds);
        Assert.Equal("1.0.0", config.AgentVersion);
        Assert.True(config.SendConsoleLogs);
    }

    [Fact]
    public void Test_ResolveSafePath_Prevents_Directory_Traversal()
    {
        string baseDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "test_root"));
        Directory.CreateDirectory(baseDir);

        // Safe relative path
        string? safe = FileCommandHandler.ResolveSafePath(baseDir, "csgo/cfg/server.cfg");
        Assert.NotNull(safe);
        Assert.StartsWith(baseDir, safe);

        // Malicious directory traversal attempt
        string? escaped = FileCommandHandler.ResolveSafePath(baseDir, "../../../etc/passwd");
        Assert.Null(escaped);

        string? escapedWin = FileCommandHandler.ResolveSafePath(baseDir, "..\\..\\windows\\system32");
        Assert.Null(escapedWin);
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

            ThreadDispatcher.GameDirectory = tempDir;
            var config = new AgentConfig();
            var collector = new StatsCollector(null!, config);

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
