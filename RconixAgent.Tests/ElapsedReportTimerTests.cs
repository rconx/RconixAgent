using RconixAgent.Services;

namespace RconixAgent.Tests;

public class ElapsedReportTimerTests
{
    [Fact]
    public void ElapsedTimerQueuesCollectionAndRearmsOnlyAfterWorldUpdate()
    {
        ManualTimeProvider time = new();
        Queue<Action> worldUpdates = new();
        int reports = 0;
        using ElapsedReportTimer timer = new(TimeSpan.FromSeconds(5), worldUpdates.Enqueue,
            () => reports++, time);

        timer.Start();
        Assert.Equal(0, reports);
        ManualTimer elapsed = Assert.Single(time.Timers);
        Assert.Equal(TimeSpan.FromSeconds(5), elapsed.DueTime);
        Assert.Equal(Timeout.InfiniteTimeSpan, elapsed.Period);

        // No simulation ticks are needed to expire the elapsed-time timer.
        elapsed.Fire();
        Assert.Equal(0, reports);
        Assert.Equal(Timeout.InfiniteTimeSpan, elapsed.DueTime);
        Assert.Single(worldUpdates);

        worldUpdates.Dequeue()();
        Assert.Equal(1, reports);
        Assert.Equal(TimeSpan.FromSeconds(5), elapsed.DueTime);
        elapsed.Fire();
        worldUpdates.Dequeue()();
        Assert.Equal(2, reports);
    }

    [Fact]
    public void StopAndReconnectDiscardQueuedAndRacingCallbacks()
    {
        ManualTimeProvider time = new();
        Queue<Action> worldUpdates = new();
        int reports = 0;
        using ElapsedReportTimer timer = new(TimeSpan.FromSeconds(5), worldUpdates.Enqueue,
            () => reports++, time);
        timer.Start();
        ManualTimer oldSession = time.Timers[0];
        oldSession.Fire();
        timer.Stop();
        timer.Start();
        // A thread-pool callback may already be running when its timer is disposed.
        oldSession.Fire();
        while (worldUpdates.TryDequeue(out Action? callback))
        {
            callback();
        }

        Assert.Equal(0, reports);
        Assert.True(oldSession.IsDisposed);
        Assert.Equal(1, oldSession.ChangeCount);
        time.Timers[1].Fire();
        worldUpdates.Dequeue()();
        Assert.Equal(1, reports);
    }

    [Fact]
    public void DisposePreventsQueuedReportsAndRestart()
    {
        ManualTimeProvider time = new();
        Queue<Action> worldUpdates = new();
        int reports = 0;
        ElapsedReportTimer timer = new(TimeSpan.FromSeconds(5), worldUpdates.Enqueue,
            () => reports++, time);
        timer.Start();
        time.Timers[0].Fire();
        timer.Dispose();
        worldUpdates.Dequeue()();
        timer.Start();

        Assert.Equal(0, reports);
        Assert.Single(time.Timers);
        Assert.True(time.Timers[0].IsDisposed);
    }

    [Fact]
    public void DelayedWorldUpdateDoesNotShiftCadenceAndMissedSlotsDoNotBurst()
    {
        ManualTimeProvider time = new();
        Queue<Action> worldUpdates = new();
        int reports = 0;
        using ElapsedReportTimer timer = new(TimeSpan.FromSeconds(60), worldUpdates.Enqueue,
            () => reports++, time);
        timer.Start();
        ManualTimer elapsed = time.Timers[0];
        elapsed.Fire(); // 60 seconds
        time.Advance(TimeSpan.FromMilliseconds(20));
        worldUpdates.Dequeue()();
        Assert.Equal(TimeSpan.FromMilliseconds(59980), elapsed.DueTime);
        elapsed.Fire(); // 120 seconds, rather than 120.020
        time.Advance(TimeSpan.FromSeconds(130));
        worldUpdates.Dequeue()();
        Assert.Equal(2, reports);
        Assert.Empty(worldUpdates);
        Assert.Equal(TimeSpan.FromSeconds(50), elapsed.DueTime); // Next slot is 300 seconds
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        public List<ManualTimer> Timers { get; } = [];
        private long _timestamp;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _timestamp;
        public void Advance(TimeSpan elapsed) => _timestamp += elapsed.Ticks;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            ManualTimer timer = new(callback, state, Advance);
            Timers.Add(timer);
            return timer;
        }
    }

    private sealed class ManualTimer(TimerCallback callback, object? state, Action<TimeSpan> advance) : ITimer
    {
        public TimeSpan DueTime { get; private set; }
        public TimeSpan Period { get; private set; }
        public int ChangeCount { get; private set; }
        public bool IsDisposed { get; private set; }

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            Assert.False(IsDisposed);
            ChangeCount++;
            DueTime = dueTime;
            Period = period;
            return true;
        }

        public void Fire()
        {
            if (DueTime != Timeout.InfiniteTimeSpan)
            {
                advance(DueTime);
            }
            DueTime = Timeout.InfiniteTimeSpan;
            callback(state);
        }

        public void Dispose() => IsDisposed = true;

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
