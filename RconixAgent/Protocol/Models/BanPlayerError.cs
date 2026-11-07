namespace RconixAgent.Protocol.Models;

/// <summary>
/// Why the agent server refused to ban a player.
/// </summary>
public static class BanPlayerError
{
    public const string AlreadyBanned = "ALREADY_BANNED";
    public const string ReasonTooLong = "REASON_TOO_LONG";
    public const string InvalidDuration = "INVALID_DURATION";
    public const string Error = "ERROR";
}
