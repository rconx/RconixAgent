using System.Text.Json.Serialization;
using CounterStrikeSharp.API.Core;
using RconixAgent.Protocol.Models;

namespace RconixAgent.Config;

/// <summary>
/// Only <see cref="AuthToken"/> is written to the generated config file; the remaining settings are optional overrides
/// that fall back to their defaults when absent from the file.
/// </summary>
public class AgentConfig : BasePluginConfig
{
    public const string PlaceholderAuthToken = "CHANGE_ME_AGENT_AUTH_TOKEN";

    private static readonly Dictionary<string, RolePermissions> DefaultRoles = new(StringComparer.Ordinal)
    {
        ["OWNER"] = new RolePermissions { Flags = ["@css/root"], Immunity = 100 },
        ["ADMIN"] = new RolePermissions { Immunity = 75 },
        ["MODERATOR"] = new RolePermissions { Immunity = 50 },
        ["VIEWER"] = new RolePermissions { Immunity = 25 }
    };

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

    /// <summary>
    /// Lets the panel read and change rcon_password; the agent then reports it and accepts SET_RCON_PASSWORD.
    /// </summary>
    [JsonPropertyName("RconServerManagementEnabled")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? RconServerManagementEnabledOverride { get; set; }

    /// <summary>
    /// Permissions granted to project members by role name; a role missing here keeps its default permissions.
    /// </summary>
    [JsonPropertyName("Roles")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyDictionary<string, RolePermissions>? RolesOverride { get; set; }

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
    public bool RconServerManagementEnabled
    {
        get => RconServerManagementEnabledOverride ?? false;
        set => RconServerManagementEnabledOverride = value;
    }

    public RolePermissions? GetRolePermissions(string role)
    {
        if (RolesOverride != null && RolesOverride.TryGetValue(role, out RolePermissions? configured))
        {
            return configured;
        }
        return DefaultRoles.GetValueOrDefault(role);
    }

    [JsonIgnore]
    public bool IsAuthTokenConfigured =>
        !string.IsNullOrWhiteSpace(AuthToken) && !string.Equals(AuthToken, PlaceholderAuthToken, StringComparison.Ordinal);
}
