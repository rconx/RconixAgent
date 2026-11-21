using System.Text.Json.Serialization;

namespace RconixAgent.Protocol.Models;

public sealed class KickPlayerRequest
{
    [JsonPropertyName("steam_id")]
    public ulong SteamId { get; set; }

    [JsonPropertyName("reason")]
    public string? Reason { get; set; }

    /// <summary>
    /// When the ban expires, in Unix epoch milliseconds. Sent only when the reason is <see cref="KickReason.BANNED"/>,
    /// and null for a permanent ban.
    /// </summary>
    [JsonPropertyName("expires_at")]
    public long? ExpiresAt { get; set; }
}
