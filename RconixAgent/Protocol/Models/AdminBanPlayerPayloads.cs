using System.Text.Json.Serialization;

namespace RconixAgent.Protocol.Models;

/// <summary>
/// Asks the server to ban a player on behalf of an admin; the player is kicked only once the server has banned them.
/// </summary>
public sealed class AdminBanPlayerRequest
{
    /// <summary>
    /// SteamID64 of the admin who bans the player, or 0 for the server console.
    /// </summary>
    [JsonPropertyName("actor_steam_id")]
    public ulong ActorSteamId { get; set; }

    /// <summary>
    /// Nickname of the admin who bans the player, or null for the server console.
    /// </summary>
    [JsonPropertyName("actor_nickname")]
    public string? ActorNickname { get; set; }

    [JsonPropertyName("steam_id")]
    public ulong SteamId { get; set; }

    /// <summary>
    /// Nickname of the banned player, or null when they are not on the server and are banned by their SteamID64.
    /// Always written, as null rather than left out.
    /// </summary>
    [JsonPropertyName("nickname")]
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public string? Nickname { get; set; }

    /// <summary>
    /// How long the ban lasts; 0 bans the player permanently.
    /// </summary>
    [JsonPropertyName("duration_seconds")]
    public long DurationSeconds { get; set; }

    [JsonPropertyName("reason")]
    public string? Reason { get; set; }
}

public sealed class AdminBanPlayerResponse
{
    [JsonPropertyName("success")]
    public bool Success { get; set; }

    /// <summary>
    /// Why the ban failed, one of <see cref="BanPlayerError"/>; null on success.
    /// </summary>
    [JsonPropertyName("error")]
    public string? Error { get; set; }

    /// <summary>
    /// When the ban expires, or null for a permanent ban.
    /// </summary>
    [JsonPropertyName("expires_at")]
    public long? ExpiresAt { get; set; }
}
