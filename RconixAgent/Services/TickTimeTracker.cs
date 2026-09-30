using System;
using System.Diagnostics;
using CounterStrikeSharp.API.Core;
using RconixAgent.Protocol.Models;

namespace RconixAgent.Services;

/// <summary>
/// Measures the real wall-clock duration of server ticks and aggregates it between reports.
/// All members must be called on the main game thread.
/// </summary>
public sealed class TickTimeTracker
{
    private long _lastTickTimestamp;
    private long _totalTicks;
    private long _minTicks = long.MaxValue;
    private long _maxTicks;
    private int _sampleCount;

    public void Register(BasePlugin plugin)
    {
        plugin.RegisterListener<Listeners.OnTick>(OnTick);

        // Ticks stop while hibernating or changing maps; drop the gap so it isn't counted as a single long tick
        plugin.RegisterListener<Listeners.OnServerHibernationUpdate>(_ => _lastTickTimestamp = 0);
        plugin.RegisterListener<Listeners.OnMapStart>(_ => _lastTickTimestamp = 0);
    }

    private void OnTick()
    {
        long now = Stopwatch.GetTimestamp();
        if (_lastTickTimestamp != 0)
        {
            long elapsed = now - _lastTickTimestamp;
            _totalTicks += elapsed;
            _minTicks = Math.Min(_minTicks, elapsed);
            _maxTicks = Math.Max(_maxTicks, elapsed);
            _sampleCount++;
        }
        _lastTickTimestamp = now;
    }

    /// <summary>
    /// Returns tick time stats collected since the previous call and starts a new measurement window.
    /// Returns null if no ticks were measured.
    /// </summary>
    public TickTimeInfo? GetAndReset()
    {
        if (_sampleCount == 0)
        {
            return null;
        }

        TickTimeInfo info = new TickTimeInfo
        {
            AvgMs = ToMilliseconds((double)_totalTicks / _sampleCount),
            MinMs = ToMilliseconds(_minTicks),
            MaxMs = ToMilliseconds(_maxTicks)
        };

        _totalTicks = 0;
        _minTicks = long.MaxValue;
        _maxTicks = 0;
        _sampleCount = 0;
        return info;
    }

    private static double ToMilliseconds(double stopwatchTicks) => stopwatchTicks * 1000.0 / Stopwatch.Frequency;
}
