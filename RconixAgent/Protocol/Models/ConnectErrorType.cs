using System.Text.Json.Serialization;

namespace RconixAgent.Protocol.Models;

[JsonConverter(typeof(JsonStringEnumConverter<ConnectErrorType>))]
public enum ConnectErrorType
{
    [JsonStringEnumMemberName("GENERIC")]
    Generic,
    [JsonStringEnumMemberName("REDIRECT")]
    Redirect,
    [JsonStringEnumMemberName("ALREADY_AUTHENTICATED")]
    AlreadyAuthenticated,
    [JsonStringEnumMemberName("INVALID_TOKEN")]
    InvalidToken
}
