using System;
using System.Text.Json.Serialization;

namespace RconixAgent.Protocol.Models;

public sealed class PlayerConnectedEventPayload
{
    [JsonPropertyName("slot")]
    public int Slot { get; set; }

    [JsonPropertyName("nickname")]
    public string? Nickname { get; set; }

    [JsonPropertyName("steam_id")]
    public string? SteamId { get; set; }

    [JsonPropertyName("ip_address")]
    public string? IpAddress { get; set; }

    [JsonPropertyName("ping")]
    public uint Ping { get; set; }

    [JsonPropertyName("team")]
    public string Team { get; set; } = PlayerTeam.NONE;

    [JsonPropertyName("reason")]
    public string? Reason { get; set; }

    [JsonPropertyName("timestamp")]
    public long Timestamp { get; set; }
}

public sealed class PlayerDisconnectedEventPayload
{
    [JsonPropertyName("slot")]
    public int Slot { get; set; }

    [JsonPropertyName("steam_id")]
    public string? SteamId { get; set; }

    [JsonPropertyName("reason")]
    public int Reason { get; set; }

    [JsonPropertyName("timestamp")]
    public long Timestamp { get; set; }
}
