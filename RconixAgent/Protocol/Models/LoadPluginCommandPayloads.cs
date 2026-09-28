using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace RconixAgent.Protocol.Models;

public sealed class LoadPluginRequest
{
    [JsonPropertyName("plugin_name")]
    public string PluginName { get; set; } = string.Empty;

    [JsonPropertyName("file_name")]
    public string? FileName { get; set; }

    [JsonPropertyName("content_base64")]
    public string? ContentBase64 { get; set; }
}
