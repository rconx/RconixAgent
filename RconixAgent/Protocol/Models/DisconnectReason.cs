namespace RconixAgent.Protocol.Models;

/// <summary>
/// Why the agent disconnects from the server, sent in the DISCONNECT message right before the connection is closed.
/// A server shutdown is sent with the reason the engine gives for it instead, such as "restart" or "quit".
/// </summary>
public static class DisconnectReason
{
    public const string Crash = "CRASH";
    public const string PluginUnloaded = "PLUGIN_UNLOADED";
    public const string PluginReloaded = "PLUGIN_RELOADED";
}
