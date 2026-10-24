namespace RconixAgent.Protocol;

/// <summary>
/// 1-byte Message Type Codes for the RconixAgent WebSocket protocol.
/// A response to a message is sent with the same message ID and message type as the request.
/// </summary>
public enum MessageType : byte
{
    Connect = 1,
    Report = 2,
    PlayerConnect = 3,
    PlayerDisconnect = 4,
    // Codes 5 (console logs), 6 (command execution), and 10 (log streaming requests) are retired.
    ListFiles = 7,
    ReadFile = 8,
    ReadFileError = 9
}
