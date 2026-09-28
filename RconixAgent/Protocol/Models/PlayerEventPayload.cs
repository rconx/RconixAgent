using System;
using System.Text.Json.Serialization;

namespace RconixAgent.Protocol.Models;

public sealed class PlayerConnectedEventPayload
{
    [JsonPropertyName("slot")]
    public int Slot { get; set; }

    [JsonPropertyName("nickname")]
    public string Nickname { get; set; } = string.Empty;

    [JsonPropertyName("steam_id")]
    public string SteamId { get; set; } = string.Empty;

    [JsonPropertyName("ip_address")]
    public string IpAddress { get; set; } = string.Empty;

    [JsonPropertyName("reason")]
    public string? Reason { get; set; }

    [JsonPropertyName("timestamp")]
    public long Timestamp { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
}

public sealed class PlayerDisconnectedEventPayload
{
    [JsonPropertyName("slot")]
    public int Slot { get; set; }

    [JsonPropertyName("steam_id")]
    public string SteamId { get; set; } = string.Empty;

    [JsonPropertyName("reason")]
    public string? Reason { get; set; }

    [JsonPropertyName("timestamp")]
    public long Timestamp { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
}
