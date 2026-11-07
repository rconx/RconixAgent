using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace RconixAgent.Protocol.Models;

public sealed class ConnectPayload
{
    [JsonPropertyName("auth_token")]
    public required string AuthToken { get; set; }

    [JsonPropertyName("agent_version")]
    public required string AgentVersion { get; set; }

    [JsonPropertyName("cs_version")]
    public string? CounterStrikeVersion { get; set; }

    [JsonPropertyName("cssharp_version")]
    public string? CounterStrikeSharpVersion { get; set; }

    [JsonPropertyName("metamod_version")]
    public string? MetamodVersion { get; set; }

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

    [JsonPropertyName("server_port")]
    public int? Port { get; set; }

    /// <summary>
    /// Whether RconServerManagementEnabled is on, so the panel may manage RCON even before a password is set.
    /// </summary>
    [JsonPropertyName("rcon_management_enabled")]
    public bool RconManagementEnabled { get; set; }

    /// <summary>
    /// Sent only while RconServerManagementEnabled is on; empty when rcon_password is not set.
    /// </summary>
    [JsonPropertyName("rcon_password")]
    public string? RconPassword { get; set; }

    [JsonPropertyName("cpu_usage")]
    public double CpuUsage { get; set; }

    [JsonPropertyName("memory_info")]
    public MemoryInfo MemoryInfo { get; set; } = new();

    [JsonPropertyName("round")]
    public RoundInfo? Round { get; set; }

    [JsonPropertyName("players")]
    public IReadOnlyList<PlayerInfo> Players { get; set; } = [];

    [JsonPropertyName("plugins")]
    public IReadOnlyList<PluginInfo> Plugins { get; set; } = [];
}

public sealed class ConnectResponse
{
    [JsonPropertyName("success")]
    public bool Success { get; set; } = false;

    [JsonPropertyName("message")]
    public string? Message { get; set; }

    [JsonPropertyName("redirect_url")]
    public string? RedirectUrl { get; set; }

    [JsonPropertyName("should_reconnect")]
    public bool ShouldReconnect { get; set; } = false;
}
