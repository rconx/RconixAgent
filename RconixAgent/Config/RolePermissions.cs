using System.Text.Json.Serialization;

namespace RconixAgent.Config;

/// <summary>
/// CounterStrikeSharp admin flags, groups and immunity granted to a project member with a given role.
/// </summary>
public sealed class RolePermissions
{
    [JsonPropertyName("Flags")]
    public IReadOnlyList<string> Flags { get; set; } = [];

    [JsonPropertyName("Groups")]
    public IReadOnlyList<string> Groups { get; set; } = [];

    [JsonPropertyName("Immunity")]
    public uint Immunity { get; set; }
}
