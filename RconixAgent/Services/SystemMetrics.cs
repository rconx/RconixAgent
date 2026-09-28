using System;
using System.Diagnostics;
using RconixAgent.Protocol.Models;

namespace RconixAgent.Services;

/// <summary>
/// Collects system metrics such as process CPU and Memory usage.
/// </summary>
public static class SystemMetrics
{
    private static readonly Process CurrentProcess = Process.GetCurrentProcess();
    private static DateTime _lastSampleTime = DateTime.UtcNow;
    private static TimeSpan _lastTotalProcessorTime;
    private static double _lastCalculatedCpuUsage = 0.0;
    private static readonly object CpuLock = new();

    static SystemMetrics()
    {
        try
        {
            _lastTotalProcessorTime = CurrentProcess.TotalProcessorTime;
            _lastSampleTime = DateTime.UtcNow;
        }
        catch
        {
            _lastTotalProcessorTime = TimeSpan.Zero;
        }
    }

    /// <summary>
    /// Calculates the process CPU usage percentage between samples.
    /// Returns a value between 0.0 and 100.0.
    /// </summary>
    public static double GetCpuUsage()
    {
        lock (CpuLock)
        {
            try
            {
                var now = DateTime.UtcNow;
                CurrentProcess.Refresh();
                var currentProcessorTime = CurrentProcess.TotalProcessorTime;
                var timeElapsedMs = (now - _lastSampleTime).TotalMilliseconds;
                int processorCount = Environment.ProcessorCount > 0 ? Environment.ProcessorCount : 1;

                if (timeElapsedMs < 200) // Minimum sample interval
                {
                    if (_lastCalculatedCpuUsage > 0.0)
                    {
                        return _lastCalculatedCpuUsage;
                    }

                    // On initial connection call, compute CPU usage since process start
                    try
                    {
                        var uptimeMs = (now - CurrentProcess.StartTime.ToUniversalTime()).TotalMilliseconds;
                        if (uptimeMs > 50)
                        {
                            double initialUsage = (currentProcessorTime.TotalMilliseconds / (uptimeMs * processorCount)) * 100.0;
                            _lastCalculatedCpuUsage = Math.Clamp(Math.Round(initialUsage, 2), 0.0, 100.0);
                            return _lastCalculatedCpuUsage;
                        }
                    }
                    catch
                    {
                        // Fall through
                    }

                    return _lastCalculatedCpuUsage;
                }

                var cpuElapsedMs = (currentProcessorTime - _lastTotalProcessorTime).TotalMilliseconds;
                _lastSampleTime = now;
                _lastTotalProcessorTime = currentProcessorTime;

                double usagePercent = (cpuElapsedMs / (timeElapsedMs * processorCount)) * 100.0;
                _lastCalculatedCpuUsage = Math.Clamp(Math.Round(usagePercent, 2), 0.0, 100.0);
                return _lastCalculatedCpuUsage;
            }
            catch
            {
                return _lastCalculatedCpuUsage;
            }
        }
    }

    /// <summary>
    /// Returns current working set, private memory, and GC memory.
    /// </summary>
    public static MemoryInfo GetMemoryUsage()
    {
        try
        {
            CurrentProcess.Refresh();
            return new MemoryInfo
            {
                WorkingSetBytes = CurrentProcess.WorkingSet64,
                PrivateBytes = CurrentProcess.PrivateMemorySize64,
                GcTotalBytes = GC.GetTotalMemory(false)
            };
        }
        catch
        {
            return new MemoryInfo();
        }
    }
}
