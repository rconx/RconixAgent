using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace RconixAgent.Protocol.Models;

public sealed class ReadFileRequest
{
    [JsonPropertyName("path")]
    public string Path { get; set; } = string.Empty;
}

public sealed class ReadFileErrorResponse
{
    [JsonPropertyName("message")]
    public string Message { get; set; } = string.Empty;
}
