using RconixAgent.Protocol.Models;
using RconixAgent.Services;

namespace RconixAgent.Tests.Services;

public sealed class NetworkCollectorTests
{
    private readonly NetworkCollector _collector = new();

    [Fact]
    public void FirstSampleIsTheBaseline()
    {
        AssertBytes(_collector.Collect(Interfaces(("eth0", 5_000_000_000, 8_000_000_000))), 0, 0);
    }

    [Fact]
    public void BytesSinceThePreviousSampleAreSummedAcrossInterfaces()
    {
        _collector.Collect(Interfaces(("eth0", 5_000_000_000, 8_000_000_000), ("eth1", 1000, 2000)));

        AssertBytes(_collector.Collect(Interfaces(("eth0", 5_000_000_300, 8_000_000_500), ("eth1", 1100, 2200))), 400, 700);
        AssertBytes(_collector.Collect(Interfaces(("eth0", 5_000_000_300, 8_000_000_500), ("eth1", 1100, 2200))), 0, 0);
    }

    [Fact]
    public void CounterResetCountsNothingForThatDirectionAndBecomesTheNewBaseline()
    {
        _collector.Collect(Interfaces(("eth0", 1000, 2000)));

        AssertBytes(_collector.Collect(Interfaces(("eth0", 10, 2200))), 0, 200);
        AssertBytes(_collector.Collect(Interfaces(("eth0", 30, 2250))), 20, 50);
    }

    [Fact]
    public void AddedInterfacesAreCountedFromTheirSecondSampleAndRemovedOnesAreDropped()
    {
        _collector.Collect(Interfaces(("eth0", 1000, 2000), ("removed", 9000, 9000)));

        AssertBytes(_collector.Collect(Interfaces(("eth0", 1010, 2020), ("added", 50000, 60000))), 10, 20);
        AssertBytes(_collector.Collect(Interfaces(("eth0", 1030, 2050), ("added", 50100, 60200))), 120, 230);
    }

    [Fact]
    public void ResetDropsTrafficSinceThePreviousSample()
    {
        _collector.Collect(Interfaces(("eth0", 100, 200)));
        _collector.Reset();

        AssertBytes(_collector.Collect(Interfaces(("eth0", 10000, 20000))), 0, 0);
        AssertBytes(_collector.Collect(Interfaces(("eth0", 10005, 20010))), 5, 10);
    }

    [Fact]
    public void HostInterfacesStartWithAZeroBaseline()
    {
        NetworkInfo? first = _collector.Collect();
        NetworkInfo? second = _collector.Collect();

        // Null only where the platform cannot read interface counters
        if (first != null)
        {
            AssertBytes(first, 0, 0);
            Assert.NotNull(second);
            Assert.True(second.InBytes >= 0);
            Assert.True(second.OutBytes >= 0);
        }
    }

    private static Dictionary<string, NetworkInfo> Interfaces(params (string Id, long InBytes, long OutBytes)[] interfaces) =>
        interfaces.ToDictionary(i => i.Id, i => new NetworkInfo { InBytes = i.InBytes, OutBytes = i.OutBytes }, StringComparer.Ordinal);

    private static void AssertBytes(NetworkInfo? actual, long inBytes, long outBytes)
    {
        Assert.NotNull(actual);
        Assert.Equal(inBytes, actual.InBytes);
        Assert.Equal(outBytes, actual.OutBytes);
    }
}
