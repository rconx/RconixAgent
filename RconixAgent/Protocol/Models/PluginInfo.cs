using System.Text.Json.Serialization;

namespace RconixAgent.Protocol.Models;

public sealed class PluginInfo
{
    [JsonPropertyName("name")]
    public required string Name { get; set; }

    [JsonPropertyName("version")]
    public required string Version { get; set; }

    [JsonPropertyName("author")]
    public required string Author { get; set; }

    [JsonPropertyName("description")]
    public required string Description { get; set; }

    [JsonPropertyName("path")]
    public required string Path { get; set; }
}
