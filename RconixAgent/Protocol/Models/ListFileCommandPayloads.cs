using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace RconixAgent.Protocol.Models;

public sealed class ListFilesRequest
{
    [JsonPropertyName("path")]
    public string? Path { get; set; } = string.Empty;

    [JsonPropertyName("recursive")]
    public bool Recursive { get; set; } = false;
}

public sealed class FileItem
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("path")]
    public string Path { get; set; } = string.Empty;

    [JsonPropertyName("is_directory")]
    public bool IsDirectory { get; set; }

    [JsonPropertyName("size")]
    public long Size { get; set; }

    [JsonPropertyName("last_modified")]
    public long LastModified { get; set; }
}

public sealed class ListFilesResponse
{
    [JsonPropertyName("success")]
    public bool Success { get; set; }

    [JsonPropertyName("files")]
    public IReadOnlyList<FileItem>? Files { get; set; }

    [JsonPropertyName("error")]
    public string? Error { get; set; }
}
