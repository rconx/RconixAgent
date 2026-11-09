using System.Text.Json.Serialization;

namespace RconixAgent.Protocol.Models;

public sealed class MapChangePayload
{
    [JsonPropertyName("map")]
    public required string Map { get; set; }
}
