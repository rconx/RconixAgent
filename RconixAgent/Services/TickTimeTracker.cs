using System;
using System.Diagnostics;
using CounterStrikeSharp.API.Core;
using RconixAgent.Protocol.Models;

namespace RconixAgent.Services;

/// <summary>
/// Aggregates entity-think work duration and late tick starts between reports.
/// All members must be called on the main game thread.
/// </summary>
public sealed class TickTimeTracker
{
    private static readonly double LateTickThreshold = Stopwatch.Frequency * (1.5 / 64);
    // Keep these bounds and the overflow bucket aligned with the server's p99 calculation.
    private static readonly int[] WorkBucketUpperBoundsUs = [500, 1000, 2000, 3000, 4000, 6000, 8000, 12000, 15625];

    private readonly Func<long> _getTimestamp;
    private long? _lastTickTimestamp;
    private long? _workStartTimestamp;
    private int _count;
    private int _late;
    private long _workSumUs;
    private long _workMaxUs;
    private int[] _workHistogram = new int[10];

    public TickTimeTracker() : this(Stopwatch.GetTimestamp)
    {
    }

    internal TickTimeTracker(Func<long> getTimestamp)
    {
        _getTimestamp = getTimestamp;
    }

    public void Register(BasePlugin plugin)
    {
        plugin.RegisterListener<Listeners.OnTick>(OnTick);
        plugin.RegisterListener<Listeners.OnServerPreEntityThink>(OnPreEntityThink);
        plugin.RegisterListener<Listeners.OnServerPostEntityThink>(OnPostEntityThink);

        // Drop pause gaps and any unfinished measurement, retaining completed samples for the report.
        plugin.RegisterListener<Listeners.OnServerHibernationUpdate>(_ => ResetTickTimestamps());
        plugin.RegisterListener<Listeners.OnMapStart>(_ => ResetTickTimestamps());
    }

    internal void OnTick()
    {
        long now = _getTimestamp();
        if (_lastTickTimestamp is long previous && now - previous > LateTickThreshold)
        {
            _late++;
        }
        _lastTickTimestamp = now;
    }

    internal void OnPreEntityThink()
    {
        _workStartTimestamp = _getTimestamp();
    }

    internal void OnPostEntityThink()
    {
        if (_workStartTimestamp is not long startedAt)
        {
            return;
        }
        long elapsed = _getTimestamp() - startedAt;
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

    internal void ResetTickTimestamps()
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

        _count = 0;
        _late = 0;
        _workSumUs = 0;
        _workMaxUs = 0;
        _workHistogram = new int[10];
        return info;
    }
}
