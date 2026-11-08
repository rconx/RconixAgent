using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace RconixAgent.Protocol.Models;

public sealed class ReportPayload
{
    // Unknown until the engine reports its state, e.g. after a hot reload.
    [JsonPropertyName("is_hibernating")]
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public bool? IsHibernating { get; set; }

    [JsonPropertyName("cpu_usage")]
    public double CpuUsage { get; set; }

    [JsonPropertyName("memory_info")]
    public MemoryInfo MemoryInfo { get; set; } = new();

    /// <summary>
    /// The highest working set sampled since the previous report, at least the one in MemoryInfo.
    /// </summary>
    [JsonPropertyName("working_set_max_bytes")]
    public long WorkingSetMaxBytes { get; set; }

    [JsonPropertyName("max_players_limit")]
    public int MaxPlayersLimit { get; set; }

    [JsonPropertyName("map")]
    public string? Map { get; set; }

    /// <summary>
    /// The maps the server has downloaded from the workshop; the current map is among them if it is a workshop map.
    /// </summary>
    [JsonPropertyName("workshop_maps")]
    public IReadOnlyList<WorkshopMapInfo> WorkshopMaps { get; set; } = [];

    [JsonPropertyName("hostname")]
    public string? Hostname { get; set; }

    [JsonPropertyName("server_ip")]
    public string? ServerIp { get; set; }

    [JsonPropertyName("tick_stats")]
    public TickStatsInfo? TickStats { get; set; }

    [JsonPropertyName("round")]
    public RoundInfo? Round { get; set; }

    [JsonPropertyName("network")]
    public NetworkInfo? Network { get; set; }

    /// <summary>
    /// Sent only while RconServerManagementEnabled is on; empty when rcon_password is not set.
    /// </summary>
    [JsonPropertyName("rcon_password")]
    public string? RconPassword { get; set; }

    [JsonPropertyName("players")]
    public required IReadOnlyList<PlayerInfo> Players { get; set; }

    [JsonPropertyName("plugins")]
    public required IReadOnlyList<PluginInfo> Plugins { get; set; }
}
