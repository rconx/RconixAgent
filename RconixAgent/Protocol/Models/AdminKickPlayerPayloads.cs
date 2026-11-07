using System.Text.Json.Serialization;

namespace RconixAgent.Protocol.Models;

/// <summary>
/// Asks the server to approve an admin kicking a player; the player is kicked only once the server approves.
/// </summary>
public sealed class AdminKickPlayerRequest
{
    /// <summary>
    /// SteamID64 of the admin who kicks the player, or 0 for the server console.
    /// </summary>
    [JsonPropertyName("actor_steam_id")]
    public ulong ActorSteamId { get; set; }

    /// <summary>
    /// Nickname of the admin who kicks the player, or null for the server console.
    /// </summary>
    [JsonPropertyName("actor_nickname")]
    public string? ActorNickname { get; set; }

    [JsonPropertyName("steam_id")]
    public ulong SteamId { get; set; }

    [JsonPropertyName("nickname")]
    public string Nickname { get; set; } = string.Empty;
}

public sealed class AdminKickPlayerResponse
{
    [JsonPropertyName("success")]
    public bool Success { get; set; }
}
