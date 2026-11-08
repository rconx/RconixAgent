using Microsoft.Extensions.Logging;
using RconixAgent.Protocol;
using RconixAgent.Services;

namespace RconixAgent.Handlers;

/// <summary>
/// Routes incoming WebSocket messages to appropriate handlers and dispatches responses.
/// Called on the WebSocket receiving thread, only for a registered connection; the handlers post only their game actions
/// to the main game thread, and drop them, and their responses, once that connection has been lost.
/// </summary>
public sealed class MessageDispatcher
{
    private readonly PlayerCommandHandler _playerCommandHandler;
    private readonly RconCommandHandler _rconCommandHandler;
    private readonly MapCommandHandler _mapCommandHandler;
    private readonly ILogger _logger;

    public MessageDispatcher(
        PlayerCommandHandler playerCommandHandler,
        RconCommandHandler rconCommandHandler,
        MapCommandHandler mapCommandHandler,
        ILogger logger)
    {
        _playerCommandHandler = playerCommandHandler;
        _rconCommandHandler = rconCommandHandler;
        _mapCommandHandler = mapCommandHandler;
        _logger = logger;
    }

    public void Dispatch(IAgentConnection connection, AgentMessage message)
    {
        _logger.LogDebug("Received message ID: {MessageId}, Type: {Type} ({TypeCode}), Payload size: {Length} bytes",
            message.MessageId, message.Type, message.TypeCode, message.Payload.Length);

        switch (message.Type)
        {
            case MessageType.KickPlayer:
                _playerCommandHandler.HandleKickPlayer(connection, message);
                break;
            case MessageType.GrantRole:
                _playerCommandHandler.HandleGrantRole(connection, message);
                break;
            case MessageType.SetRconPassword:
                _rconCommandHandler.HandleSetRconPassword(connection, message);
                break;
            case MessageType.ChangeMap:
                _mapCommandHandler.HandleChangeMap(connection, message);
                break;
            default:
                _logger.LogWarning("No handler registered for message type {Type} ({TypeCode})", message.Type, message.TypeCode);
                break;
        }
    }
}
