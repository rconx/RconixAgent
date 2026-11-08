using System;
using System.Threading;

namespace RconixAgent.Services;

/// <summary>
/// Keeps the highest working set sampled between reports, so a report carries the peak of its window
/// and not only the reading taken when it is sent. Thread-safe.
/// </summary>
public sealed class MemoryPeakTracker
{
    private readonly Lock _lock = new();
    private long _peakBytes;

    public void Record(long workingSetBytes)
    {
        lock (_lock)
        {
            _peakBytes = Math.Max(_peakBytes, workingSetBytes);
        }
    }

    /// <summary>
    /// Discards the samples of the current window.
    /// </summary>
    public void Reset()
    {
        lock (_lock)
        {
            _peakBytes = 0;
        }
    }

    /// <summary>
    /// Returns the peak working set since the previous report, including the reading taken for this one,
    /// and starts a new window.
    /// </summary>
    public long GetAndReset(long currentBytes)
    {
        lock (_lock)
        {
            long peak = Math.Max(_peakBytes, currentBytes);
            _peakBytes = 0;
            return peak;
        }
    }
}
