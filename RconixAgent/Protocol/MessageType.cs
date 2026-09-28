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
    ConsoleLog = 5,
    ExecCommand = 6,
    ListFiles = 7,
    ReadFile = 8,
    UnloadPlugin = 9,
    ReloadPlugin = 10,
    LoadPlugin = 11
}
