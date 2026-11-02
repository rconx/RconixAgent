using System.Text.Json.Serialization;

namespace RconixAgent.Protocol.Models;

/// <summary>
/// New value of rcon_password; an empty password turns RCON off.
/// </summary>
public sealed class SetRconPasswordRequest
{
    [JsonPropertyName("password")]
    public string? Password { get; set; }
}

public sealed class SetRconPasswordResponse
{
    [JsonPropertyName("success")]
    public bool Success { get; set; }

    [JsonPropertyName("error")]
    public string? Error { get; set; }
}
