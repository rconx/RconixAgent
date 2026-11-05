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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReportCarriesTheRconPasswordOnlyWhileManagementIsEnabled(bool enabled)
    {
        Queue<Action> worldUpdates = new();
        StatsCollector stats = new(null!, new AgentConfig { RconServerManagementEnabled = enabled }, "",
            new TickTimeTracker(), new NetworkCollector(() => new Dictionary<string, NetworkInfo>()),
            worldUpdates.Enqueue, rconPassword: new FakeRconPassword("Xv8q-2LmT-r9Wd-Kp4z"));
        stats.Reset();

        Task<ReportPayload> pending = stats.GetReportPayload();
        worldUpdates.Dequeue()();
        ReportPayload report = await pending;

        using JsonDocument json = JsonDocument.Parse(AgentMessage.CreateJson(1, MessageType.Report, report).Payload);
        Assert.Equal(enabled, json.RootElement.TryGetProperty("rcon_password", out JsonElement password));
        if (enabled)
        {
            Assert.Equal("Xv8q-2LmT-r9Wd-Kp4z", password.GetString());
        }
    }

    [Fact]
    public async Task ReportMethodDispatchesGameReadsAndReturnsCompletedPayloadOffThread()
    {
        using ThreadLocal<bool> onGameThread = new();
        Queue<Action> worldUpdates = new();
        int reads = 0;
        NetworkCollector network = new(() =>
        {
            Assert.False(onGameThread.Value);
            reads++;
            return new Dictionary<string, NetworkInfo>
            {
                ["eth0"] = new() { InBytes = reads * 100, OutBytes = reads * 200 }
            };
        });
        StatsCollector stats = new(null!, new AgentConfig(), "", new TickTimeTracker(), network,
            worldUpdates.Enqueue);
        stats.OnHibernationUpdate(true);
        stats.Reset();
        await Task.Run(stats.ResetSystemCollection);

        Task<ReportPayload> pending = stats.GetReportPayload();
        Assert.False(pending.IsCompleted);
        Assert.Equal(1, reads);
        onGameThread.Value = true;
        worldUpdates.Dequeue()();
        onGameThread.Value = false;
        stats.OnHibernationUpdate(false);
        ReportPayload report = await pending;

        Assert.True(report.IsHibernating);
        Assert.Equal(100, report.Network!.InBytes);
        Assert.Equal(200, report.Network.OutBytes);
        Assert.Equal(2, reads);
        Assert.Empty(worldUpdates);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CancelledCollectionDoesNotReadGameOrSystemState(bool connect)
    {
        Queue<Action> worldUpdates = new();
        int reads = 0;
        NetworkCollector network = new(() =>
        {
            reads++;
            return new Dictionary<string, NetworkInfo>();
        });
        StatsCollector stats = new(null!, new AgentConfig(), "", new TickTimeTracker(), network,
            worldUpdates.Enqueue);
        using CancellationTokenSource cancellation = new();
        Task pending = connect
            ? stats.GetConnectPayload(cancellation.Token)
            : stats.GetReportPayload(cancellation.Token);
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        worldUpdates.Dequeue()();
        Assert.Equal(0, reads);
    }

    [Fact]
    public async Task ConnectPayloadWaitsForFirstMapLoad()
    {
        Queue<Action> worldUpdates = new();
        StatsCollector stats = new(null!, new AgentConfig(), "", new TickTimeTracker(), new NetworkCollector(),
            worldUpdates.Enqueue, isMapLoaded: false);
        Task<ConnectPayload> pending = stats.GetConnectPayload();
        await Task.Delay(50);
        Assert.Empty(worldUpdates);

        stats.OnMapStart("de_dust2");
        while (worldUpdates.Count == 0)
        {
            await Task.Delay(10);
        }

        Assert.False(pending.IsCompleted);
    }

    [Fact]
    public async Task GameThreadFailureReachesConnectCaller()
    {
        Queue<Action> worldUpdates = new();
        // A missing plugin fails at ModuleVersion inside the dispatched callback.
        StatsCollector stats = new(null!, new AgentConfig(), "", new TickTimeTracker(), new NetworkCollector(),
            worldUpdates.Enqueue);
        Task<ConnectPayload> pending = stats.GetConnectPayload();
        worldUpdates.Dequeue()();
        await Assert.ThrowsAsync<NullReferenceException>(() => pending);
    }
}
