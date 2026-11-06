using System;
using System.Diagnostics;
using RconixAgent.Game;
using RconixAgent.Protocol.Models;

namespace RconixAgent.Services;

/// <summary>
/// Aggregates entity-think work duration and late tick starts between reports.
/// Collection stays disabled until a registered reporting session starts.
/// All members must be called on the main game thread.
/// </summary>
public sealed class TickTimeTracker
{
    private static readonly double LateTickThreshold = Stopwatch.Frequency * (1.5 / 64);
    // Keep these bounds and the overflow bucket aligned with the server's p99 calculation.
    private static readonly int[] WorkBucketUpperBoundsUs = [500, 1000, 2000, 3000, 4000, 6000, 8000, 12000, 15625];

    private bool _isCollecting;
    private long? _lastTickTimestamp;
    private long? _workStartTimestamp;
    private int _count;
    private int _late;
    private long _workSumUs;
    private long _workMaxUs;
    private int[] _workHistogram = new int[10];

    /// <summary>
    /// Subscribes to the tick events of the game server. Must be called on the main game thread.
    /// </summary>
    public TickTimeTracker(IGameServer game)
    {
        game.Tick += (_, e) => OnTick(e.Timestamp);
        game.EntityThinkStarted += (_, e) => OnEntityThinkStarted(e.Timestamp);
        game.EntityThinkEnded += (_, e) => OnEntityThinkEnded(e.Timestamp);

        // Drop pause gaps and any unfinished measurement, retaining completed samples for the report.
        game.HibernationChanged += (_, _) => ResetTickTimestamps();
        game.MapStarted += (_, _) => ResetTickTimestamps();
    }

    /// <summary>
    /// Starts a fresh reporting session after the agent registers.
    /// </summary>
    public void StartCollection()
    {
        StopCollection();
        _isCollecting = true;
    }

    /// <summary>
    /// Stops collection and discards samples and timing baselines from the old session.
    /// </summary>
    public void StopCollection()
    {
        _isCollecting = false;
        ResetWindow();
        ResetTickTimestamps();
    }

    private void OnTick(long now)
    {
        if (!_isCollecting)
        {
            return;
        }

        if (_lastTickTimestamp is long previous && now - previous > LateTickThreshold)
        {
            _late++;
        }
        _lastTickTimestamp = now;
    }

    private void OnEntityThinkStarted(long now)
    {
        if (_isCollecting)
        {
            _workStartTimestamp = now;
        }
    }

    private void OnEntityThinkEnded(long now)
    {
        if (!_isCollecting || _workStartTimestamp is not long startedAt)
        {
            return;
        }
        long elapsed = now - startedAt;
        _workStartTimestamp = null;

        double workMicroseconds = elapsed * 1_000_000.0 / Stopwatch.Frequency;
        long workUs = (long)workMicroseconds;
        _count++;
        _workSumUs += workUs;
        _workMaxUs = Math.Max(_workMaxUs, workUs);

        int bucket = 0;
        while (bucket < WorkBucketUpperBoundsUs.Length && workMicroseconds > WorkBucketUpperBoundsUs[bucket])
        {
            bucket++;
        }
        _workHistogram[bucket]++;
    }

    private void ResetTickTimestamps()
    {
        _lastTickTimestamp = null;
        _workStartTimestamp = null;
    }

    /// <summary>
    /// Returns work statistics since the previous report and starts a new window.
    /// Returns null when no complete ticks were measured.
    /// </summary>
    public TickStatsInfo? GetAndReset()
    {
        TickStatsInfo? info = _count == 0 ? null : new TickStatsInfo
        {
            Count = _count,
            Late = _late,
            WorkSumUs = _workSumUs,
            WorkMaxUs = _workMaxUs,
            WorkHistogram = _workHistogram
        };

        ResetWindow();
        return info;
    }

    private void ResetWindow()
    {
        _count = 0;
        _late = 0;
        _workSumUs = 0;
        _workMaxUs = 0;
        _workHistogram = new int[10];
    }
}
