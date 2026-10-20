using System;
using System.Threading;

namespace RconixAgent.Services;

/// <summary>
/// Uses elapsed time to queue reports on the game thread, even while the server hibernates.
/// Start, Stop and Dispose, and the dispatched callbacks, must run on the game thread.
/// </summary>
internal sealed class ElapsedReportTimer : IDisposable
{
    private readonly TimeSpan _interval;
    private readonly Action<Action> _dispatch;
    private readonly Action _report;
    private readonly TimeProvider _timeProvider;
    private ITimer? _timer;
    private int _generation;
    private long _startedAt;
    private bool _isDisposed;

    public ElapsedReportTimer(TimeSpan interval, Action<Action> dispatch, Action report,
        TimeProvider? timeProvider = null)
    {
        _interval = interval;
        _dispatch = dispatch;
        _report = report;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public void Start()
    {
        if (_isDisposed)
        {
            return;
        }

        Stop();
        int generation = _generation;
        _startedAt = _timeProvider.GetTimestamp();
        // One shot: do not accumulate callbacks if a world update is delayed.
        _timer = _timeProvider.CreateTimer(_ => _dispatch(() => Report(generation)), null,
            Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _timer.Change(_interval, Timeout.InfiniteTimeSpan);
    }

    public void Stop()
    {
        _generation++;
        _timer?.Dispose();
        _timer = null;
    }

    private void Report(int generation)
    {
        if (_isDisposed || generation != _generation)
        {
            return;
        }

        try
        {
            _report();
        }
        finally
        {
            if (!_isDisposed && generation == _generation)
            {
                TimeSpan elapsed = _timeProvider.GetElapsedTime(_startedAt);
                // Keep the original cadence; skip missed slots instead of sending a burst.
                double intervals = Math.Floor(elapsed.TotalSeconds / _interval.TotalSeconds) + 1;
                TimeSpan nextDue = TimeSpan.FromSeconds(intervals * _interval.TotalSeconds);
                _timer?.Change(nextDue - elapsed, Timeout.InfiniteTimeSpan);
            }
        }
    }

    public void Dispose()
    {
        _isDisposed = true;
        Stop();
    }
}
