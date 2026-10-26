using System.Text.Json.Serialization;
namespace RconixAgent.Protocol.Models;

[JsonConverter(typeof(JsonStringEnumConverter<KickReason>))]
public enum KickReason
{
    KICKED,
    BANNED
}
