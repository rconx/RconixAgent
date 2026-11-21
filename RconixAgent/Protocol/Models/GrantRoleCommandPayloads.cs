using System.Text.Json.Serialization;

namespace RconixAgent.Protocol.Models;

/// <summary>
/// Project role of a player who is a member of the server's project; a null role revokes the previously granted one.
/// </summary>
public sealed class GrantRoleRequest
{
    [JsonPropertyName("steam_id")]
    public ulong SteamId { get; set; }

    [JsonPropertyName("role")]
    public string? Role { get; set; }

    /// <summary>
    /// The language the player has chosen on Rconix, such as "en" or "ru"; applied with the role unless
    /// LanguageSyncEnabled is off.
    /// </summary>
    [JsonPropertyName("language")]
    public string? Language { get; set; }
}
