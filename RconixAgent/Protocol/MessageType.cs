namespace RconixAgent.Protocol;

/// <summary>
/// 1-byte Message Type Codes for the RconixAgent WebSocket protocol.
/// A response to a message is sent with the same message ID and message type as the request.
/// Every message except CONNECT and OK is confirmed by the receiver with an OK carrying the same message ID;
/// the sender re-sends the message until it is confirmed.
/// </summary>
public enum MessageType : byte
{
    Connect = 1,
    Report = 2,
    PlayerConnect = 3,
    PlayerDisconnect = 4,
    PlayerChat = 11,
    KickPlayer = 12,
    Ok = 13
}
