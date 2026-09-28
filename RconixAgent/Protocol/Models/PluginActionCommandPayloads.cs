using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace RconixAgent.Protocol.Models;

public sealed class PluginActionRequest
{
    [JsonPropertyName("plugin_name")]
    public string PluginName { get; set; } = string.Empty;
}

public sealed class PluginActionResponse
{
    [JsonPropertyName("success")]
    public bool Success { get; set; }

    [JsonPropertyName("plugin_name")]
    public string PluginName { get; set; } = string.Empty;

    [JsonPropertyName("action")]
    public string Action { get; set; } = string.Empty; // "unload", "reload", "load"

    [JsonPropertyName("message")]
    public string Message { get; set; } = string.Empty;

    [JsonPropertyName("error")]
    public string? Error { get; set; }
}