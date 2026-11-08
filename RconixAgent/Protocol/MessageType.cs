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
    PlayerChat = 11,
    KickPlayer = 12,
    RoundStart = 13,
    GrantRole = 14,
    SetRconPassword = 15,
    AdminKickPlayer = 16,
    AdminBanPlayer = 17,
    ChangeMap = 18,
    Disconnect = 19,
    MapChange = 20
}
