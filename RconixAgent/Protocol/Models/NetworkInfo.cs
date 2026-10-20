using System.Text.Json.Serialization;

namespace RconixAgent.Protocol.Models;

/// <summary>
/// Bytes transferred during a reporting interval, not lifetime totals or rates.
/// </summary>
public sealed class NetworkInfo
{
    [JsonPropertyName("in_bytes")]
    public long InBytes { get; set; }

    [JsonPropertyName("out_bytes")]
    public long OutBytes { get; set; }
}
