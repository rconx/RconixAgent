using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace RconixAgent.Protocol.Models;

public sealed class ConnectPayload
{
    [JsonPropertyName("auth_token")]
    public string AuthToken { get; set; } = string.Empty;

    [JsonPropertyName("agent_version")]
    public string AgentVersion { get; set; } = string.Empty;

    [JsonPropertyName("counter_strike_version")]
    public string CounterStrikeVersion { get; set; } = string.Empty;

    [JsonPropertyName("counter_strike_sharp_version")]
    public string CounterStrikeSharpVersion { get; set; } = string.Empty;

    [JsonPropertyName("metamod_version")]
    public string MetamodVersion { get; set; } = string.Empty;

    [JsonPropertyName("max_players_limit")]
    public int MaxPlayersLimit { get; set; }

    [JsonPropertyName("map")]
    public string Map { get; set; } = string.Empty;

    [JsonPropertyName("server_ip")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ServerIp { get; set; }

    [JsonPropertyName("port")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Port { get; set; }

    [JsonPropertyName("cpu_usage")]
    public double CpuUsage { get; set; }

    [JsonPropertyName("memory_usage")]
    public MemoryInfo MemoryUsage { get; set; } = new();

    [JsonPropertyName("players")]
    public List<PlayerInfo> Players { get; set; } = new();

    [JsonPropertyName("plugins")]
    public List<PluginInfo> Plugins { get; set; } = new();
}

public sealed class ConnectResponse
{
    [JsonPropertyName("success")]
    public bool Success { get; set; } = false;

    [JsonPropertyName("error")]
    public string? Error { get; set; }
}

