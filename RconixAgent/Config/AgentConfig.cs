using System.Text.Json.Serialization;
using CounterStrikeSharp.API.Core;

namespace RconixAgent.Config;

public class AgentConfig : BasePluginConfig
{
    [JsonPropertyName("ServerUrl")]
    public string ServerUrl { get; set; } = "http://localhost:8080/cs2/cssharp";

    [JsonPropertyName("AuthToken")]
    public string AuthToken { get; set; } = "CHANGE_ME_AGENT_AUTH_TOKEN";

    [JsonPropertyName("ReportIntervalSeconds")]
    public int ReportIntervalSeconds { get; set; } = 60;

    [JsonPropertyName("AgentVersion")]
    public string AgentVersion { get; set; } = "1.0.0";

    [JsonPropertyName("ServerIp")]
    public string ServerIp { get; set; } = "";

    [JsonPropertyName("ServerPort")]
    public int ServerPort { get; set; } = 0;

    [JsonPropertyName("SendConsoleLogs")]
    public bool SendConsoleLogs { get; set; } = true;

    [JsonPropertyName("ReconnectDelaySeconds")]
    public int ReconnectDelaySeconds { get; set; } = 5;

    [JsonPropertyName("AllowedFileRoot")]
    public string AllowedFileRoot { get; set; } = "";
}
