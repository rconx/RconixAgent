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
    ListFiles = 7,
    ReadFile = 8,
    ReadFileError = 9,
    PlayerChat = 11,
    KickPlayer = 12
}
