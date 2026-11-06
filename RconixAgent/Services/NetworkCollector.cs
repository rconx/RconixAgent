using System.Net.NetworkInformation;
using RconixAgent.Protocol.Models;

namespace RconixAgent.Services;

/// <summary>
/// Collects host/container interface byte deltas. Calls must be serialized on the reporting worker.
/// </summary>
public sealed class NetworkCollector
{
    private IReadOnlyDictionary<string, NetworkInfo>? _previous;

    /// <summary>
    /// Drops the old reporting window, including traffic while disconnected.
    /// </summary>
    public void Reset() => _previous = null;

    /// <summary>
    /// Returns interval bytes of the host interfaces and advances the baseline. The first sample establishes
    /// a baseline and returns zero; unavailable counters return null and reset it.
    /// </summary>
    public NetworkInfo? Collect()
    {
        IReadOnlyDictionary<string, NetworkInfo> counters;
        try
        {
            counters = ReadCounters();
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

        return Collect(counters);
    }

    /// <summary>
    /// Returns bytes transferred since the previous interface counters and makes these counters the new baseline.
    /// </summary>
    internal NetworkInfo Collect(IReadOnlyDictionary<string, NetworkInfo> counters)
    {
        NetworkInfo result = new();
        if (_previous != null)
        {
            foreach (KeyValuePair<string, NetworkInfo> entry in counters)
            {
                if (_previous.TryGetValue(entry.Key, out NetworkInfo? previous))
                {
                    // A reset or rollover starts a new baseline for that direction.
                    result.InBytes += Math.Max(0, entry.Value.InBytes - previous.InBytes);
                    result.OutBytes += Math.Max(0, entry.Value.OutBytes - previous.OutBytes);
                }
            }
        }

        _previous = counters;
        return result;
    }

    private static Dictionary<string, NetworkInfo> ReadCounters()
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
