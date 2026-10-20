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

    [JsonPropertyName("hostname")]
    public string? Hostname { get; set; }

    [JsonPropertyName("server_ip")]
    public string? ServerIp { get; set; }

    [JsonPropertyName("server_port")]
    public int? Port { get; set; }

    [JsonPropertyName("send_console_logs")]
    public bool SendConsoleLogs { get; set; }

    [JsonPropertyName("allow_remote_exec")]
    public bool AllowRemoteExec { get; set; }

    [JsonPropertyName("cpu_usage")]
    public double CpuUsage { get; set; }

    [JsonPropertyName("memory_info")]
    public MemoryInfo MemoryInfo { get; set; } = new();

    [JsonPropertyName("players")]
    public IReadOnlyList<PlayerInfo> Players { get; set; } = [];

    [JsonPropertyName("plugins")]
    public IReadOnlyList<PluginInfo> Plugins { get; set; } = [];
}

public sealed class ConnectResponse
{
    [JsonPropertyName("error_type")]
    public ConnectErrorType ErrorType { get; set; } = ConnectErrorType.Generic;

    [JsonPropertyName("redirect_url")]
    public string? RedirectUrl { get; set; }

    [JsonPropertyName("success")]
    public bool Success { get; set; } = false;

    [JsonPropertyName("error")]
    public string? Error { get; set; }
}

