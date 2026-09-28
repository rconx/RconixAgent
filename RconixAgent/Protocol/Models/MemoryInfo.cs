using System.Text.Json.Serialization;

namespace RconixAgent.Protocol.Models;

public sealed class MemoryInfo
{
    [JsonPropertyName("working_set_bytes")]
    public long WorkingSetBytes { get; set; }

    [JsonPropertyName("working_set_mb")]
    public double WorkingSetMb => System.Math.Round(WorkingSetBytes / (1024.0 * 1024.0), 2);

    [JsonPropertyName("private_bytes")]
    public long PrivateBytes { get; set; }

    [JsonPropertyName("gc_total_bytes")]
    public long GcTotalBytes { get; set; }
}
