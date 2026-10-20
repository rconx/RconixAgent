using System.Net.NetworkInformation;
using System.Text.Json;
using RconixAgent.Protocol;
using RconixAgent.Protocol.Models;
using RconixAgent.Services;

namespace RconixAgent.Tests;

public class NetworkCollectorTests
{
    [Fact]
    public void ReportsOnlyIntervalBytesAcrossMultipleInterfaces()
    {
        IReadOnlyDictionary<string, NetworkInfo> sample = new Dictionary<string, NetworkInfo>
        {
            ["eth0"] = Counters(5_000_000_000, 8_000_000_000),
            ["eth1"] = Counters(1000, 2000)
        };
        NetworkCollector collector = new(() => sample);
        AssertBytes(collector.Collect(), 0, 0);

        sample = new Dictionary<string, NetworkInfo>
        {
            ["eth0"] = Counters(5_000_000_300, 8_000_000_500),
            ["eth1"] = Counters(1100, 2200)
        };
        AssertBytes(collector.Collect(), 400, 700);
        AssertBytes(collector.Collect(), 0, 0);
    }

    [Fact]
    public void InterfaceChangesAndCounterResetsDoNotSendLifetimeTotals()
    {
        IReadOnlyDictionary<string, NetworkInfo> sample = new Dictionary<string, NetworkInfo>
        {
            ["eth0"] = Counters(1000, 2000),
            ["removed"] = Counters(9000, 9000)
        };
        NetworkCollector collector = new(() => sample);
        collector.Collect();
        sample = new Dictionary<string, NetworkInfo>
        {
            ["eth0"] = Counters(10, 2200),
            ["new"] = Counters(50000, 60000)
        };
        AssertBytes(collector.Collect(), 0, 200);
        sample = new Dictionary<string, NetworkInfo>
        {
            ["eth0"] = Counters(30, 2250),
            ["new"] = Counters(50100, 60200)
        };
        AssertBytes(collector.Collect(), 120, 250);
    }

    [Fact]
    public void ResetExcludesDisconnectedTraffic()
    {
        NetworkInfo sample = Counters(100, 200);
        NetworkCollector collector = new(() => new Dictionary<string, NetworkInfo> { ["eth0"] = sample });
        collector.Collect();
        collector.Reset();
        sample = Counters(10000, 20000);
        AssertBytes(collector.Collect(), 0, 0);
        sample = Counters(10005, 20010);
        AssertBytes(collector.Collect(), 5, 10);
    }

    [Fact]
    public void UnavailableSampleResetsBaselineInsteadOfSpanningIntervals()
    {
        bool unavailable = false;
        NetworkInfo sample = Counters(100, 200);
        NetworkCollector collector = new(() => unavailable
            ? throw new NetworkInformationException()
            : new Dictionary<string, NetworkInfo> { ["eth0"] = sample });
        collector.Collect();
        unavailable = true;
        Assert.Null(collector.Collect());
        unavailable = false;
        sample = Counters(10000, 20000);
        AssertBytes(collector.Collect(), 0, 0);
        sample = Counters(10005, 20010);
        AssertBytes(collector.Collect(), 5, 10);
    }

    [Fact]
    public void ReportSerializesNetworkContractAs64BitByteCounts()
    {
        ReportPayload payload = new()
        {
            Network = Counters(5_000_000_000, 8_000_000_000),
            Players = [],
            Plugins = []
        };
        AgentMessage message = AgentMessage.CreateJson(1, MessageType.Report, payload);
        using JsonDocument json = JsonDocument.Parse(message.Payload);
        JsonElement network = json.RootElement.GetProperty("network");
        Assert.Equal(5_000_000_000, network.GetProperty("in_bytes").GetInt64());
        Assert.Equal(8_000_000_000, network.GetProperty("out_bytes").GetInt64());
    }

    [Fact]
    public void RegistrationPrimesBaselineBeforeFirstDelayedReportAndReconnect()
    {
        NetworkInfo sample = Counters(1_000_000, 2_000_000);
        NetworkCollector network = new(() => new Dictionary<string, NetworkInfo> { ["eth0"] = sample });
        TickTimeTracker ticks = new();
        StatsCollector stats = new(null!, new Config.AgentConfig(), "", ticks, network);

        stats.Reset();
        stats.ResetSystemCollection();
        sample = Counters(1_000_100, 2_000_200);
        AssertBytes(network.Collect(), 100, 200);

        stats.StopCollection();
        sample = Counters(5_000_000, 6_000_000);
        stats.Reset();
        stats.ResetSystemCollection();
        sample = Counters(5_000_050, 6_000_080);
        AssertBytes(network.Collect(), 50, 80);
    }

    private static NetworkInfo Counters(long incoming, long outgoing) => new() { InBytes = incoming, OutBytes = outgoing };

    private static void AssertBytes(NetworkInfo? actual, long incoming, long outgoing)
    {
        Assert.NotNull(actual);
        Assert.Equal(incoming, actual.InBytes);
        Assert.Equal(outgoing, actual.OutBytes);
    }
}
