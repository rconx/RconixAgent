namespace RconixAgent.Protocol;

/// <summary>
/// 2-byte Message Type Codes for the RconixAgent WebSocket protocol.
/// </summary>
public enum MessageType : short
{
    Connect = 1,
    ConnectResponse = 2,
    Report = 3,
    ReportResponse = 4,
    PlayerConnect = 5,
    PlayerDisconnect = 6,
    ConsoleLog = 7,
    ExecCommand = 8,
    ExecCommandResponse = 9,
    ListFiles = 10,
    ListFilesResponse = 11,
    ReadFile = 12,
    ReadFileResponse = 13,
    UnloadPlugin = 14,
    UnloadPluginResponse = 15,
    ReloadPlugin = 16,
    ReloadPluginResponse = 17,
    LoadPlugin = 18,
    LoadPluginResponse = 19
}
