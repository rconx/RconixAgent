using System.Text.Json;
using RconixAgent.Config;
using RconixAgent.Protocol;
using RconixAgent.Protocol.Models;
using RconixAgent.Services;

namespace RconixAgent.Tests;

public class ReportCollectionTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [InlineData(null)]
    public void ReportAlwaysIncludesHibernationState(bool? isHibernating)
    {
        ReportPayload report = new() { IsHibernating = isHibernating, Players = [], Plugins = [] };
        AgentMessage message = AgentMessage.CreateJson(1, MessageType.Report, report);
        using JsonDocument json = JsonDocument.Parse(message.Payload);
        JsonElement state = json.RootElement.GetProperty("is_hibernating");
        if (isHibernating.HasValue)
        {
            Assert.Equal(isHibernating.Value, state.GetBoolean());
        }
        else
        {
            Assert.Equal(JsonValueKind.Null, state.ValueKind);
        }
    }

    [Fact]
    public async Task GameSnapshotDoesNotSampleNetworkAndWorkerPreservesSnapshot()
    {
        int reads = 0;
        NetworkCollector network = new(() =>
        {
            reads++;
            return new Dictionary<string, NetworkInfo>
            {
                ["eth0"] = new() { InBytes = reads * 100, OutBytes = reads * 200 }
            };
        });
        StatsCollector stats = new(null!, new AgentConfig(), "", new TickTimeTracker(), network);
        Assert.Null(stats.GetReportPayload().IsHibernating);
        stats.OnHibernationUpdate(true);
        stats.Reset();
        ReportPayload snapshot = stats.GetReportPayload();
        stats.OnHibernationUpdate(false);
        Assert.Equal(0, reads);
        Assert.Null(snapshot.Network);

        await Task.Run(() =>
        {
            stats.ResetSystemCollection();
            stats.CompleteReportPayload(snapshot);
        });

        Assert.True(snapshot.IsHibernating);
        Assert.Equal(100, snapshot.Network!.InBytes);
        Assert.Equal(200, snapshot.Network.OutBytes);
        Assert.False(stats.GetReportPayload().IsHibernating);
        Assert.Equal(2, reads);
    }
}
