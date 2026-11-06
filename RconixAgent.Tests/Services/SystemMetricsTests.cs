using RconixAgent.Protocol.Models;
using RconixAgent.Services;

namespace RconixAgent.Tests.Services;

public sealed class SystemMetricsTests
{
    [Fact]
    public async Task CpuUsageIsAPercentage()
    {
        double first = SystemMetrics.GetCpuUsage();
        await Task.Delay(250);
        double second = SystemMetrics.GetCpuUsage();

        Assert.InRange(first, 0, 100);
        Assert.InRange(second, 0, 100);
    }

    [Fact]
    public void MemoryInfoDescribesThisProcess()
    {
        MemoryInfo memory = SystemMetrics.GetMemoryInfo();

        Assert.True(memory.TotalMemory > 0);
        Assert.True(memory.WorkingSetBytes > 0);
        Assert.True(memory.PrivateBytes >= 0);
        Assert.True(memory.GcTotalBytes > 0);
    }
}
