using RconixAgent.Services;

namespace RconixAgent.Tests.Services;

public sealed class MemoryPeakTrackerTests
{
    [Fact]
    public void ReportCarriesTheHighestSampleOfItsWindow()
    {
        MemoryPeakTracker tracker = new();
        tracker.Record(300);
        tracker.Record(900);
        tracker.Record(500);

        Assert.Equal(900, tracker.GetAndReset(400));
    }

    [Fact]
    public void ReadingTakenForTheReportCountsWhenItIsTheHighest()
    {
        MemoryPeakTracker tracker = new();
        tracker.Record(300);

        Assert.Equal(700, tracker.GetAndReset(700));
    }

    [Fact]
    public void NextWindowStartsWithoutThePreviousPeak()
    {
        MemoryPeakTracker tracker = new();
        tracker.Record(900);
        tracker.GetAndReset(400);
        tracker.Record(500);

        Assert.Equal(500, tracker.GetAndReset(200));
    }

    [Fact]
    public void ResetDiscardsSamplesFromTheOldSession()
    {
        MemoryPeakTracker tracker = new();
        tracker.Record(900);
        tracker.Reset();

        Assert.Equal(400, tracker.GetAndReset(400));
    }
}
