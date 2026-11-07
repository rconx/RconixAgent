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
    /// The folder the map was published from, which is usually its map name, e.g. "mp_raid".
    /// </summary>
    [JsonPropertyName("source_folder")]
    public string? SourceFolder { get; set; }
}
