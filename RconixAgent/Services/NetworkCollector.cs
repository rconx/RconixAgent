using System.Net.NetworkInformation;
using RconixAgent.Protocol.Models;

namespace RconixAgent.Services;

/// <summary>
/// Collects host/container interface byte deltas. Calls must be serialized on the reporting worker.
/// </summary>
public sealed class NetworkCollector
{
    private readonly Func<IReadOnlyDictionary<string, NetworkInfo>> _readCounters;
    private IReadOnlyDictionary<string, NetworkInfo>? _previous;

    public NetworkCollector() : this(ReadCounters)
    {
    }

    public NetworkCollector(Func<IReadOnlyDictionary<string, NetworkInfo>> readCounters)
    {
        _readCounters = readCounters;
    }

    /// <summary>
    /// Drops the old reporting window, including traffic while disconnected.
    /// </summary>
    public void Reset() => _previous = null;

    /// <summary>
    /// Returns interval bytes and advances the baseline. The first sample establishes
    /// a baseline and returns zero; unavailable counters return null and reset it.
    /// </summary>
    public NetworkInfo? Collect()
    {
        try
        {
            IReadOnlyDictionary<string, NetworkInfo> current = _readCounters();
            NetworkInfo result = new();
            if (_previous != null)
            {
                foreach (KeyValuePair<string, NetworkInfo> entry in current)
                {
                    if (_previous.TryGetValue(entry.Key, out NetworkInfo? previous))
                    {
                        // A reset or rollover starts a new baseline for that direction.
                        result.InBytes += Math.Max(0, entry.Value.InBytes - previous.InBytes);
                        result.OutBytes += Math.Max(0, entry.Value.OutBytes - previous.OutBytes);
                    }
                }
            }

            _previous = current;
            return result;
        }
        catch (NetworkInformationException)
        {
            Reset();
            return null;
        }
        catch (PlatformNotSupportedException)
        {
            Reset();
            return null;
        }
    }

    private static IReadOnlyDictionary<string, NetworkInfo> ReadCounters()
    {
        Dictionary<string, NetworkInfo> counters = new(StringComparer.Ordinal);
        foreach (NetworkInterface networkInterface in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (networkInterface.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                networkInterface.OperationalStatus != OperationalStatus.Up)
            {
                continue;
            }

            IPInterfaceStatistics statistics = networkInterface.GetIPStatistics();
            counters[networkInterface.Id] = new NetworkInfo
            {
                InBytes = statistics.BytesReceived,
                OutBytes = statistics.BytesSent
            };
        }

        return counters;
    }
}
