using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace RconixAgent.Protocol.Models;

/// <summary>
/// A map the server has downloaded from the workshop.
/// </summary>
public sealed class WorkshopMapInfo
{
    [JsonPropertyName("workshop_id")]
    public ulong WorkshopId { get; set; }

    /// <summary>
    /// The title of the workshop item, e.g. "Raid - Black Ops II".
    /// </summary>
    [JsonPropertyName("title")]
    public string? Title { get; set; }

    /// <summary>
    /// The names of the maps in the workshop item, as the game reports the map once loaded, e.g. "de_sneid".
    /// </summary>
    [JsonPropertyName("maps")]
    public IReadOnlyList<string> Maps { get; set; } = [];
}
