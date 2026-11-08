namespace RconixAgent.Protocol.Models;

/// <summary>
/// Why the agent disconnects from the server, sent in the DISCONNECT message right before the connection is closed.
/// </summary>
public static class DisconnectReason
{
    public const string Shutdown = "SHUTDOWN";
    public const string Restart = "RESTART";
    public const string Crash = "CRASH";
    public const string PluginUnloaded = "PLUGIN_UNLOADED";
    public const string PluginReloaded = "PLUGIN_RELOADED";

    /// <summary>
    /// The reason for a server shutdown, from the reason the engine gives for it, such as "restart" or "quit".
    /// </summary>
    public static string FromShutdownReason(string? engineReason) =>
        engineReason != null && engineReason.Contains("restart", StringComparison.OrdinalIgnoreCase) ? Restart : Shutdown;
}
