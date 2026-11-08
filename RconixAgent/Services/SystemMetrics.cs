using System;
using System.Diagnostics;
using System.Threading;
using RconixAgent.Protocol.Models;

namespace RconixAgent.Services;

/// <summary>
/// Collects system metrics such as process CPU and Memory usage.
/// </summary>
public static class SystemMetrics
{
    private static readonly Lock SampleLock = new();
    private static readonly Process CurrentProcess = Process.GetCurrentProcess();
    private static readonly int ProcessorCount = Math.Max(1, Environment.ProcessorCount);

    private static CpuSample _lastSample = InitializeSample();

    private sealed record CpuSample(long Timestamp, long ProcessorTicks, double CpuUsage);

    private static CpuSample InitializeSample()
    {
        try
        {
            long now = Stopwatch.GetTimestamp();
            long cpuTicks = CurrentProcess.TotalProcessorTime.Ticks;
            double uptimeSeconds = (DateTime.UtcNow - CurrentProcess.StartTime.ToUniversalTime()).TotalSeconds;

            double initialUsage = 0.0;
            if (uptimeSeconds > 0.1)
            {
                double cpuSeconds = TimeSpan.FromTicks(cpuTicks).TotalSeconds;
                initialUsage = Math.Clamp(Math.Round((cpuSeconds / (uptimeSeconds * ProcessorCount)) * 100.0, 2), 0.0, 100.0);
            }

            return new CpuSample(now, cpuTicks, initialUsage);
        }
        catch
        {
            return new CpuSample(Stopwatch.GetTimestamp(), 0, 0.0);
        }
    }

    /// <summary>
    /// Calculates the process CPU usage percentage between samples.
    /// Returns a value between 0.0 and 100.0.
    /// </summary>
    public static double GetCpuUsage()
    {
        lock (SampleLock)
        {
            return ReadCpuUsage();
        }
    }

    private static double ReadCpuUsage()
    {
        try
        {
            CpuSample prev = _lastSample;
            long now = Stopwatch.GetTimestamp();

            CurrentProcess.Refresh();
            long currentCpuTicks = CurrentProcess.TotalProcessorTime.Ticks;
            double elapsedSeconds = Stopwatch.GetElapsedTime(prev.Timestamp, now).TotalSeconds;

            if (elapsedSeconds < 0.2)
            {
                return prev.CpuUsage;
            }

            double cpuSeconds = TimeSpan.FromTicks(currentCpuTicks - prev.ProcessorTicks).TotalSeconds;
            double usage = Math.Clamp(Math.Round((cpuSeconds / (elapsedSeconds * ProcessorCount)) * 100.0, 2), 0.0, 100.0);

            _lastSample = new CpuSample(now, currentCpuTicks, usage);
            return usage;
        }
        catch
        {
            return _lastSample.CpuUsage;
        }
    }

    private static long GetTotalMemory()
    {
        try
        {
            long totalMemory = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
            return Math.Max(totalMemory, 0);
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>
    /// Returns the current working set of this process, or 0 when it cannot be read.
    /// </summary>
    public static long GetWorkingSetBytes()
    {
        lock (SampleLock)
        {
            try
            {
                CurrentProcess.Refresh();
                return CurrentProcess.WorkingSet64;
            }
            catch
            {
                return 0;
            }
        }
    }

    /// <summary>
    /// Returns current working set, private memory, and GC memory.
    /// </summary>
    public static MemoryInfo GetMemoryInfo()
    {
        lock (SampleLock)
        {
            return ReadMemoryInfo();
        }
    }

    private static MemoryInfo ReadMemoryInfo()
    {
        try
        {
            CurrentProcess.Refresh();
            return new MemoryInfo
            {
                TotalMemory = GetTotalMemory(),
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
