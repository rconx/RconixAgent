using System.Text.Json.Serialization;

namespace RconixAgent.Protocol.Models;

public sealed class MemoryInfo
{
    [JsonPropertyName("total_memory")]
    public long TotalMemory { get; set; }

    [JsonPropertyName("working_set_bytes")]
    public long WorkingSetBytes { get; set; }
}
