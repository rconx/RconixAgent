using System.Text.Json.Serialization;

namespace RconixAgent.Protocol.Models;

public sealed class SendConsoleLogsRequest
{
    [JsonPropertyName("duration")]
    public int Duration { get; set; }
}
