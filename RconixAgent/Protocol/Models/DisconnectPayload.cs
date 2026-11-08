using System.Text.Json.Serialization;

namespace RconixAgent.Protocol.Models;

public sealed class DisconnectPayload
{
    [JsonPropertyName("reason")]
    public string Reason { get; set; } = DisconnectReason.Shutdown;
}
