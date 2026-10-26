using System.Text.Json.Serialization;

namespace RconixAgent.Protocol.Models;

public sealed class PlayerChatMessagePayload
{
    [JsonPropertyName("steam_id")]
    public ulong SteamId { get; set; }

    [JsonPropertyName("nickname")]
    public string? Nickname { get; set; }

    [JsonPropertyName("team")]
    public string Team { get; set; } = PlayerTeam.NONE;

    [JsonPropertyName("chat_type")]
    public string ChatType { get; set; } = PlayerChatType.ALL;

    [JsonPropertyName("message")]
    public required string Message { get; set; }

    [JsonPropertyName("timestamp")]
    public long Timestamp { get; set; }
}
