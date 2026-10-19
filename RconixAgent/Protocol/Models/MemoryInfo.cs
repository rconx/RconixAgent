using System.Text.Json.Serialization;

namespace RconixAgent.Protocol.Models;

public sealed class MemoryInfo
{
    [JsonPropertyName("total_memory")]
    public long TotalMemory { get; set; }

    [JsonPropertyName("working_set_bytes")]
    public long WorkingSetBytes { get; set; }

    [JsonPropertyName("private_bytes")]
    public long PrivateBytes { get; set; }

    [JsonPropertyName("gc_total_bytes")]
    public long GcTotalBytes { get; set; }
}
