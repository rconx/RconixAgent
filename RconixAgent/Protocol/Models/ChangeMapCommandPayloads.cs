using System.Text.Json.Serialization;

namespace RconixAgent.Protocol.Models;

/// <summary>
/// The map to change to: either a map by name or a workshop item by ID. When both are given, the map name wins.
/// </summary>
public sealed class ChangeMapRequest
{
    [JsonPropertyName("map")]
    public string? Map { get; set; }

    [JsonPropertyName("workshop_id")]
    public long? WorkshopId { get; set; }
}
