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
    PlayerChat = 5,
    KickPlayer = 6,
    RoundStart = 7,
    GrantRole = 8,
    SetRconPassword = 9,
    AdminKickPlayer = 10,
    AdminBanPlayer = 11,
    ChangeMap = 12,
    Disconnect = 13,
    MapChange = 14
}
