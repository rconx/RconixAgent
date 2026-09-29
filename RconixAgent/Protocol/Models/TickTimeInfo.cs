using System.Text.Json.Serialization;

namespace RconixAgent.Protocol.Models;

public sealed class TickTimeInfo
{
    [JsonPropertyName("avg_ms")]
    public double AvgMs { get; set; }

    [JsonPropertyName("min_ms")]
    public double MinMs { get; set; }

    [JsonPropertyName("max_ms")]
    public double MaxMs { get; set; }
}
