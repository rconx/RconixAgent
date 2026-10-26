using System.Text.Json.Serialization;
using CounterStrikeSharp.API.Core;

namespace RconixAgent.Config;

/// <summary>
/// Only <see cref="AuthToken"/> is written to the generated config file; the remaining settings are optional overrides
/// that fall back to their defaults when absent from the file.
/// </summary>
public class AgentConfig : BasePluginConfig
{
    public const string PlaceholderAuthToken = "CHANGE_ME_AGENT_AUTH_TOKEN";

    [JsonPropertyName("AuthToken")]
    public string AuthToken { get; set; } = PlaceholderAuthToken;

    [JsonPropertyName("ServerUrl")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ServerUrlOverride { get; set; }

    [JsonPropertyName("ReportIntervalSeconds")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ReportIntervalSecondsOverride { get; set; }

    [JsonPropertyName("ReconnectDelaySeconds")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ReconnectDelaySecondsOverride { get; set; }

    [JsonPropertyName("ConnectResponseTimeoutSeconds")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ConnectResponseTimeoutSecondsOverride { get; set; }

    [JsonIgnore]
    public string ServerUrl
    {
        get => ServerUrlOverride ?? "ws://localhost:8080/cs2/cssharp";
        set => ServerUrlOverride = value;
    }

    [JsonIgnore]
    public int ReportIntervalSeconds
    {
        get => ReportIntervalSecondsOverride ?? 60;
        set => ReportIntervalSecondsOverride = value;
    }

    [JsonIgnore]
    public int ReconnectDelaySeconds
    {
        get => ReconnectDelaySecondsOverride ?? 5;
        set => ReconnectDelaySecondsOverride = value;
    }

    [JsonIgnore]
    public int ConnectResponseTimeoutSeconds
    {
        get => ConnectResponseTimeoutSecondsOverride ?? 10;
        set => ConnectResponseTimeoutSecondsOverride = value;
    }

    [JsonIgnore]
    public bool IsAuthTokenConfigured =>
        !string.IsNullOrWhiteSpace(AuthToken) && !string.Equals(AuthToken, PlaceholderAuthToken, StringComparison.Ordinal);
}
