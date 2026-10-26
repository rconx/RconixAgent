using System.Text.Json.Serialization;

namespace RconixAgent.Protocol.Models;

public sealed class KickPlayerRequest
{
    [JsonPropertyName("steam_id")]
    public ulong SteamId { get; set; }

    [JsonPropertyName("reason")]
    public string? Reason { get; set; }
}
