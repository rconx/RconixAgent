using System.Diagnostics;
using NSubstitute;
using RconixAgent.Game;
using RconixAgent.Protocol.Models;
using RconixAgent.Services;
using RconixAgent.Tests.Support;

namespace RconixAgent.Tests.Services;

public sealed class TickTimeTrackerTests
{
    private readonly IGameServer _game = Substitute.For<IGameServer>();
    private readonly TickTimeTracker _tracker;

    public TickTimeTrackerTests()
    {
        _tracker = new TickTimeTracker(_game);
        _tracker.StartCollection();
    }

    [Fact]
    public void WindowWithoutCompletedTicksHasNoStats()
    {
        Assert.Null(_tracker.GetAndReset());
    }

    [Fact]
    public void TicksAreIgnoredUntilCollectionStarts()
    {
        TickTimeTracker tracker = new(_game);
        RecordTick(0, 1000);
        RecordTick(10_000_000, 2000);
        Assert.Null(tracker.GetAndReset());

        tracker.StartCollection();
        Assert.Null(tracker.GetAndReset());
        RecordTick(20_000_000, 500);

        TickStatsInfo stats = Stats(tracker);
        Assert.Equal(1, stats.Count);
        Assert.Equal(0, stats.Late);
        Assert.Equal(500L, stats.WorkSumUs);
    }

    [Fact]
    public void CompletedTicksMeasureTheEntityThinkWork()
    {
        RecordTick(0, 1000);
        RecordTick(15625, 2500);
        RecordTick(31250, 14200);

        TickStatsInfo stats = Stats(_tracker);
        Assert.Equal(3, stats.Count);
        Assert.Equal(0, stats.Late);
        Assert.Equal(17700L, stats.WorkSumUs);
        Assert.Equal(14200L, stats.WorkMaxUs);
        Assert.Equal([0, 1, 0, 1, 0, 0, 0, 0, 1, 0], stats.WorkHistogram);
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
    [InlineData(1_000_000, 9)]
    public void WorkHistogramBucketsIncludeTheirUpperBound(double workUs, int bucket)
    {
        RecordTick(0, workUs);

        TickStatsInfo stats = Stats(_tracker);
        int[] expected = new int[10];
        expected[bucket] = 1;
        Assert.Equal(expected, stats.WorkHistogram);
        Assert.Equal((long)workUs, stats.WorkSumUs);
        Assert.Equal((long)workUs, stats.WorkMaxUs);
    }

    [Theory]
    [InlineData(15625, 0)]
    [InlineData(23437.5, 0)]
    [InlineData(23438, 1)]
    [InlineData(1_000_000, 1)]
    public void TickIsLateOnlyWhenItStartsMoreThanOneAndAHalfTickIntervalsAfterThePreviousOne(double intervalUs, int late)
    {
        RecordTick(0, 1000);
        RecordTick(intervalUs, 1000);

        Assert.Equal(late, Stats(_tracker).Late);
    }

    [Fact]
    public void EachReportStartsANewWindowThatContinuesFromTheLastTickStart()
    {
        RecordTick(0, 1000);
        TickStatsInfo first = Stats(_tracker);
        Assert.Null(_tracker.GetAndReset());

        RecordTick(30000, 2000);
        TickStatsInfo second = Stats(_tracker);

        Assert.Equal(1, second.Count);
        Assert.Equal(1, second.Late);
        Assert.Equal(2000L, second.WorkSumUs);
        Assert.Equal(2000L, second.WorkMaxUs);
        Assert.Equal([0, 1, 0, 0, 0, 0, 0, 0, 0, 0], first.WorkHistogram);
        Assert.Equal([0, 0, 1, 0, 0, 0, 0, 0, 0, 0], second.WorkHistogram);

        RecordTick(45625, 500);
        Assert.Equal(0, Stats(_tracker).Late);
    }

    [Fact]
    public void HibernationDropsTheGapAndUnfinishedWorkButKeepsCompletedTicks()
    {
        RecordTick(0, 1000);
        Tick(At(15625));
        ThinkStarted(At(15625));
        _game.HibernationChanged += Raise.EventWith(new HibernationChangedEventArgs(true));
        ThinkEnded(At(10_000_000));
        RecordTick(10_000_000, 2000);

        TickStatsInfo stats = Stats(_tracker);
        Assert.Equal(2, stats.Count);
        Assert.Equal(0, stats.Late);
        Assert.Equal(3000L, stats.WorkSumUs);
        Assert.Equal(2000L, stats.WorkMaxUs);
    }

    [Fact]
    public void WorkEndWithoutAStartIsIgnored()
    {
        ThinkEnded(At(1000));
        Assert.Null(_tracker.GetAndReset());

        RecordTick(0, 1000);
        ThinkEnded(At(5000));
        Assert.Equal(1, Stats(_tracker).Count);
    }

    [Fact]
    public void StoppingCollectionDiscardsUnreportedTicksAndIgnoresLaterOnes()
    {
        RecordTick(0, 1000);
        RecordTick(30000, 2000);
        _tracker.StopCollection();
        RecordTick(10_000_000, 3000);

        Assert.Null(_tracker.GetAndReset());
    }

    [Fact]
    public void RestartingCollectionDiscardsThePreviousSessionWithoutCountingThePauseAsLate()
    {
        RecordTick(0, 1000);
        RecordTick(30000, 2000);
        _tracker.StopCollection();
        RecordTick(10_000_000, 3000);
        _tracker.StartCollection();
        Assert.Null(_tracker.GetAndReset());

        RecordTick(20_000_000, 500);

        TickStatsInfo stats = Stats(_tracker);
        Assert.Equal(1, stats.Count);
        Assert.Equal(0, stats.Late);
        Assert.Equal(500L, stats.WorkSumUs);
        Assert.Equal(500L, stats.WorkMaxUs);
        Assert.Equal([1, 0, 0, 0, 0, 0, 0, 0, 0, 0], stats.WorkHistogram);
    }

    [Fact]
    public void StartingCollectionAgainDiscardsTheCurrentSession()
    {
        RecordTick(0, 1000);
        _tracker.StartCollection();
        Assert.Null(_tracker.GetAndReset());

        RecordTick(10_000_000, 500);
        Assert.Equal(0, Stats(_tracker).Late);
    }

    [Fact]
    public void WorkStartedBeforeARestartIsNotCompletedAfterIt()
    {
        Tick(At(0));
        ThinkStarted(At(0));
        _tracker.StopCollection();
        _tracker.StartCollection();
        ThinkEnded(At(10_000_000));
        Assert.Null(_tracker.GetAndReset());

        RecordTick(20_000_000, 1000);
        TickStatsInfo stats = Stats(_tracker);
        Assert.Equal(1, stats.Count);
        Assert.Equal(1000L, stats.WorkSumUs);
    }

    [Fact]
    public void MapChangeDropsTheGapAndUnfinishedWorkButKeepsCompletedTicks()
    {
        RecordTick(0, 1000);
        Tick(At(15625));
        ThinkStarted(At(15625));
        _game.RaiseMapStarted();
        ThinkEnded(At(10_000_000));
        RecordTick(10_000_000, 2000);

        TickStatsInfo stats = Stats(_tracker);
        Assert.Equal(2, stats.Count);
        Assert.Equal(0, stats.Late);
        Assert.Equal(3000L, stats.WorkSumUs);
    }

    private static TickStatsInfo Stats(TickTimeTracker tracker)
    {
        TickStatsInfo? stats = tracker.GetAndReset();
        Assert.NotNull(stats);
        return stats;
    }

    private void RecordTick(double startUs, double workUs)
    {
        Tick(At(startUs));
        ThinkStarted(At(startUs));
        ThinkEnded(At(startUs) + At(workUs));
    }

    private void Tick(long timestamp) => _game.Tick += Raise.EventWith(new TickEventArgs(timestamp));

    private void ThinkStarted(long timestamp) => _game.EntityThinkStarted += Raise.EventWith(new TickEventArgs(timestamp));

    private void ThinkEnded(long timestamp) => _game.EntityThinkEnded += Raise.EventWith(new TickEventArgs(timestamp));

    private static long At(double microseconds) => (long)Math.Round(microseconds * Stopwatch.Frequency / 1_000_000);
}
