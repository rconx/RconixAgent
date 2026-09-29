using System.Text.Json.Serialization;
namespace RconixAgent.Protocol.Models;

public sealed class PlayerInfo
{
    [JsonPropertyName("slot")]
    public int Slot { get; set; }

    [JsonPropertyName("nickname")]
    public string? Nickname { get; set; }

    [JsonPropertyName("steam_id")]
    public string? SteamId { get; set; }

    [JsonPropertyName("ping")]
    public UInt32 Ping { get; set; }

    [JsonPropertyName("connected_at")]
    public long ConnectedAt { get; set; }

    [JsonPropertyName("kills")]
    public int Kills { get; set; }

    [JsonPropertyName("assists")]
    public int Assists { get; set; }

    [JsonPropertyName("deaths")]
    public int Deaths { get; set; }

    [JsonPropertyName("team")]
    public required PlayerTeam Team { get; set; }

    [JsonPropertyName("ip_address")]
    public string? IpAddress { get; set; }
}
