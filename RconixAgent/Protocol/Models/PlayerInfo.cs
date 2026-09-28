using System.Text.Json.Serialization;

namespace RconixAgent.Protocol.Models;

public sealed class PlayerInfo
{
    [JsonPropertyName("slot")]
    public int Slot { get; set; }

    [JsonPropertyName("nickname")]
    public string Nickname { get; set; } = string.Empty;

    [JsonPropertyName("steam_id")]
    public string SteamId { get; set; } = string.Empty;

    [JsonPropertyName("ping")]
    public int Ping { get; set; }

    [JsonPropertyName("connection_time")]
    public double ConnectionTime { get; set; }

    [JsonPropertyName("kills")]
    public int Kills { get; set; }

    [JsonPropertyName("assists")]
    public int Assists { get; set; }

    [JsonPropertyName("deaths")]
    public int Deaths { get; set; }

    [JsonPropertyName("team")]
    public string Team { get; set; } = "NONE";

    [JsonPropertyName("ip_address")]
    public string IpAddress { get; set; } = string.Empty;

    [JsonPropertyName("is_bot")]
    public bool IsBot { get; set; }
}
