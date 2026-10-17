using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace RconixAgent.Protocol.Models;

public sealed class ReportPayload
{
    [JsonPropertyName("cpu_usage")]
    public double CpuUsage { get; set; }

    [JsonPropertyName("total_memory")]
    public long? TotalMemory { get; set; }

    [JsonPropertyName("memory_usage")]
    public MemoryInfo MemoryUsage { get; set; } = new();

    [JsonPropertyName("max_players_limit")]
    public int MaxPlayersLimit { get; set; }

    [JsonPropertyName("map")]
    public string? Map { get; set; }

    [JsonPropertyName("tick_time")]
    public TickTimeInfo? TickTime { get; set; }

    [JsonPropertyName("players")]
    public required IReadOnlyList<PlayerInfo> Players { get; set; }

    [JsonPropertyName("plugins")]
    public required IReadOnlyList<PluginInfo> Plugins { get; set; }
}
