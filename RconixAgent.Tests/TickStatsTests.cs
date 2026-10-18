using System;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using RconixAgent.Protocol;
using RconixAgent.Protocol.Models;
using RconixAgent.Services;
using Xunit;

namespace RconixAgent.Tests;

public class TickStatsTests
{
    [Fact]
    public void EmptyWindowOmitsTickStats()
    {
        TickTimeTracker tracker = new();
        ReportPayload report = new() { TickStats = tracker.GetAndReset(), Players = [], Plugins = [] };
        using JsonDocument json = JsonDocument.Parse(AgentMessage.CreateJson(1, MessageType.Report, report).Payload);

        Assert.False(json.RootElement.TryGetProperty("tick_stats", out _));
        Assert.False(json.RootElement.TryGetProperty("tick_time", out _));
    }

    [Fact]
    public void CompletedTicksMeasureWorkInsteadOfStartIntervals()
    {
        long now = 0;
        TickTimeTracker tracker = new(() => now);
        tracker.StartCollection();
        RecordTick(tracker, ref now, 0, 1000);
        RecordTick(tracker, ref now, 15625, 2500);
        RecordTick(tracker, ref now, 31250, 14200);

        TickStatsInfo stats = Assert.IsType<TickStatsInfo>(tracker.GetAndReset());
        Assert.Equal(3, stats.Count);
        Assert.Equal(0, stats.Late);
        Assert.Equal(17700L, stats.WorkSumUs);
        Assert.Equal(14200L, stats.WorkMaxUs);
        Assert.Equal(10, stats.WorkHistogram.Count);
        Assert.Equal(stats.Count, stats.WorkHistogram.Sum());
        Assert.Equal(1, stats.WorkHistogram[1]);
        Assert.Equal(1, stats.WorkHistogram[3]);
        Assert.Equal(1, stats.WorkHistogram[8]);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(500, 0)]
    [InlineData(500.5, 1)]
    [InlineData(1000, 1)]
    [InlineData(1001, 2)]
    [InlineData(2000, 2)]
    [InlineData(2001, 3)]
    [InlineData(3000, 3)]
    [InlineData(3001, 4)]
    [InlineData(4000, 4)]
    [InlineData(4001, 5)]
    [InlineData(6000, 5)]
    [InlineData(6001, 6)]
    [InlineData(8000, 6)]
    [InlineData(8001, 7)]
    [InlineData(12000, 7)]
    [InlineData(12001, 8)]
    [InlineData(15625, 8)]
    [InlineData(15626, 9)]
    public void WorkHistogramUsesExactUpperBounds(double workUs, int expectedBucket)
    {
        long now = 0;
        TickTimeTracker tracker = new(() => now);
        tracker.StartCollection();
        RecordTick(tracker, ref now, 0, workUs);

        TickStatsInfo stats = Assert.IsType<TickStatsInfo>(tracker.GetAndReset());
        Assert.Equal(1, stats.Count);
        Assert.Equal(10, stats.WorkHistogram.Count);
        Assert.Equal(1, stats.WorkHistogram.Sum());
        Assert.Equal(1, stats.WorkHistogram[expectedBucket]);
        Assert.Equal((long)workUs, stats.WorkSumUs);
        Assert.Equal((long)workUs, stats.WorkMaxUs);
    }

    [Theory]
    [InlineData(15625, 0)]
    [InlineData(23437.5, 0)]
    [InlineData(23438, 1)]
    public void LateTicksRequireStrictlyMoreThanOneAndAHalfBudgets(double intervalUs, int expectedLate)
    {
        long now = 0;
        TickTimeTracker tracker = new(() => now);
        tracker.StartCollection();
        RecordTick(tracker, ref now, 0, 1000);
        RecordTick(tracker, ref now, intervalUs, 1000);

        TickStatsInfo stats = Assert.IsType<TickStatsInfo>(tracker.GetAndReset());
        Assert.Equal(2, stats.Count);
        Assert.Equal(expectedLate, stats.Late);
    }

    [Fact]
    public void ReportsResetCountersAndPreserveStartToStartContinuity()
    {
        long now = 0;
        TickTimeTracker tracker = new(() => now);
        tracker.StartCollection();
        RecordTick(tracker, ref now, 0, 1000);
        TickStatsInfo first = Assert.IsType<TickStatsInfo>(tracker.GetAndReset());
        Assert.Null(tracker.GetAndReset());
        RecordTick(tracker, ref now, 30000, 2000);
        TickStatsInfo second = Assert.IsType<TickStatsInfo>(tracker.GetAndReset());

        Assert.Equal(1, second.Count);
        Assert.Equal(1, second.Late);
        Assert.Equal(2000L, second.WorkSumUs);
        Assert.Equal(2000L, second.WorkMaxUs);
        Assert.Equal(1, second.WorkHistogram[2]);
        Assert.Equal(1, first.WorkHistogram[1]);
        Assert.Equal(0, first.WorkHistogram[2]);
        Assert.Null(tracker.GetAndReset());
        RecordTick(tracker, ref now, 45625, 500);
        TickStatsInfo third = Assert.IsType<TickStatsInfo>(tracker.GetAndReset());
        Assert.Equal(0, third.Late);
        Assert.Equal(500L, third.WorkMaxUs);
    }

    [Fact]
    public void PauseResetDropsGapsAndUnfinishedWorkButRetainsCompletedTicks()
    {
        long now = 0;
        TickTimeTracker tracker = new(() => now);
        tracker.StartCollection();
        RecordTick(tracker, ref now, 0, 1000);
        now = ToTimestamp(15625);
        tracker.OnTick();
        tracker.OnPreEntityThink();
        tracker.ResetTickTimestamps();
        now = ToTimestamp(10_000_000);
        tracker.OnPostEntityThink();
        RecordTick(tracker, ref now, 10_000_000, 2000);

        TickStatsInfo stats = Assert.IsType<TickStatsInfo>(tracker.GetAndReset());
        Assert.Equal(2, stats.Count);
        Assert.Equal(0, stats.Late);
        Assert.Equal(3000L, stats.WorkSumUs);
        Assert.Equal(2000L, stats.WorkMaxUs);
    }

    [Fact]
    public void PostThinkWithoutPreThinkDoesNotCreateOrDuplicateSamples()
    {
        long now = 0;
        TickTimeTracker tracker = new(() => now);
        tracker.StartCollection();
        tracker.OnPostEntityThink();
        Assert.Null(tracker.GetAndReset());
        RecordTick(tracker, ref now, 0, 1000);
        tracker.OnPostEntityThink();
        Assert.Equal(1, Assert.IsType<TickStatsInfo>(tracker.GetAndReset()).Count);
    }

    [Fact]
    public void ReportSerializesTheServerTickStatsContract()
    {
        TickStatsInfo stats = new()
        {
            Count = 3840, Late = 2, WorkSumUs = 9600000, WorkMaxUs = 14200,
            WorkHistogram = [0, 12, 900, 1800, 800, 250, 60, 15, 2, 1]
        };
        ReportPayload report = new() { TickStats = stats, Players = [], Plugins = [] };
        using JsonDocument json = JsonDocument.Parse(AgentMessage.CreateJson(1, MessageType.Report, report).Payload);
        JsonElement tick = json.RootElement.GetProperty("tick_stats");

        Assert.False(json.RootElement.TryGetProperty("tick_time", out _));
        Assert.Equal(5, tick.EnumerateObject().Count());
        Assert.Equal(3840, tick.GetProperty("count").GetInt32());
        Assert.Equal(2, tick.GetProperty("late").GetInt32());
        Assert.Equal(9600000L, tick.GetProperty("work_sum_us").GetInt64());
        Assert.Equal(14200L, tick.GetProperty("work_max_us").GetInt64());
        Assert.Equal(stats.WorkHistogram, tick.GetProperty("work_histogram").EnumerateArray().Select(item => item.GetInt32()));
    }

    [Fact]
    public void TicksBeforeRegistrationAreIgnoredAndTheImmediateReportHasNoTickStats()
    {
        long now = 0;
        int timestampReads = 0;
        TickTimeTracker tracker = new(() =>
        {
            timestampReads++;
            return now;
        });
        RecordTick(tracker, ref now, 0, 1000);
        RecordTick(tracker, ref now, 10_000_000, 2000);
        Assert.Equal(0, timestampReads);
        Assert.Null(tracker.GetAndReset());

        tracker.StartCollection();
        ReportPayload immediateReport = new() { TickStats = tracker.GetAndReset(), Players = [], Plugins = [] };
        using JsonDocument json = JsonDocument.Parse(AgentMessage.CreateJson(1, MessageType.Report, immediateReport).Payload);
        Assert.False(json.RootElement.TryGetProperty("tick_stats", out _));

        RecordTick(tracker, ref now, 20_000_000, 500);
        TickStatsInfo stats = Assert.IsType<TickStatsInfo>(tracker.GetAndReset());
        Assert.Equal(1, stats.Count);
        Assert.Equal(0, stats.Late);
        Assert.Equal(500L, stats.WorkSumUs);
    }

    [Fact]
    public void DisconnectDiscardsUnreportedSamplesAndIgnoresOfflineTicks()
    {
        long now = 0;
        TickTimeTracker tracker = new(() => now);
        tracker.StartCollection();
        RecordTick(tracker, ref now, 0, 1000);
        RecordTick(tracker, ref now, 30000, 2000);
        tracker.StopCollection();
        RecordTick(tracker, ref now, 10_000_000, 3000);
        tracker.ResetTickTimestamps();
        RecordTick(tracker, ref now, 20_000_000, 4000);

        Assert.Null(tracker.GetAndReset());
    }

    [Fact]
    public void ReconnectionStartsANewWindowWithoutOldSamplesOrALatePause()
    {
        long now = 0;
        TickTimeTracker tracker = new(() => now);
        tracker.StartCollection();
        RecordTick(tracker, ref now, 0, 1000);
        TickStatsInfo previousReport = Assert.IsType<TickStatsInfo>(tracker.GetAndReset());
        RecordTick(tracker, ref now, 30000, 2000);
        tracker.StopCollection();
        RecordTick(tracker, ref now, 10_000_000, 3000);
        tracker.StartCollection();

        Assert.Null(tracker.GetAndReset());
        RecordTick(tracker, ref now, 20_000_000, 500);
        TickStatsInfo stats = Assert.IsType<TickStatsInfo>(tracker.GetAndReset());
        Assert.Equal(1, stats.Count);
        Assert.Equal(0, stats.Late);
        Assert.Equal(500L, stats.WorkSumUs);
        Assert.Equal(500L, stats.WorkMaxUs);
        Assert.Equal(1, stats.WorkHistogram[0]);
        Assert.Equal(1, stats.WorkHistogram.Sum());
        Assert.Equal(1, previousReport.WorkHistogram[1]);
    }

    [Fact]
    public void ReconnectionDoesNotCompleteWorkStartedInTheOldSession()
    {
        long now = 0;
        TickTimeTracker tracker = new(() => now);
        tracker.StartCollection();
        tracker.OnTick();
        tracker.OnPreEntityThink();
        tracker.StopCollection();
        now = ToTimestamp(10_000_000);
        tracker.StartCollection();
        tracker.OnPostEntityThink();

        Assert.Null(tracker.GetAndReset());
        RecordTick(tracker, ref now, 20_000_000, 1000);
        TickStatsInfo stats = Assert.IsType<TickStatsInfo>(tracker.GetAndReset());
        Assert.Equal(1, stats.Count);
        Assert.Equal(0, stats.Late);
        Assert.Equal(1000L, stats.WorkSumUs);
    }

    [Fact]
    public void StartingCollectionAlwaysClearsThePreviousSession()
    {
        long now = 0;
        TickTimeTracker tracker = new(() => now);
        tracker.StartCollection();
        RecordTick(tracker, ref now, 0, 1000);
        RecordTick(tracker, ref now, 30000, 2000);
        tracker.StartCollection();

        Assert.Null(tracker.GetAndReset());
        RecordTick(tracker, ref now, 10_000_000, 500);
        TickStatsInfo stats = Assert.IsType<TickStatsInfo>(tracker.GetAndReset());
        Assert.Equal(1, stats.Count);
        Assert.Equal(0, stats.Late);
        Assert.Equal(500L, stats.WorkSumUs);
        Assert.Equal(1, stats.WorkHistogram.Sum());
    }

    private static void RecordTick(TickTimeTracker tracker, ref long now, double startUs, double workUs)
    {
        now = ToTimestamp(startUs);
        tracker.OnTick();
        tracker.OnPreEntityThink();
        now += ToTimestamp(workUs);
        tracker.OnPostEntityThink();
    }

    private static long ToTimestamp(double microseconds) => (long)Math.Round(microseconds * Stopwatch.Frequency / 1_000_000);
}
