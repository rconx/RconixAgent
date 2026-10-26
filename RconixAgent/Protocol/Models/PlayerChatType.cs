using System.Text.Json.Serialization;
namespace RconixAgent.Protocol.Models;

[JsonConverter(typeof(JsonStringEnumConverter<PlayerChatType>))]
public enum PlayerChatType
{
    ALL,
    TEAM
}
