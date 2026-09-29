using System.Text.Json.Serialization;
namespace RconixAgent.Protocol.Models;

[JsonConverter(typeof(JsonStringEnumConverter<PlayerTeam>))]
public enum PlayerTeam
{
    NONE,
    SPECTATOR,
    T,
    CT
}
