using Microsoft.Extensions.Logging;
using RconixAgent.Protocol;

namespace RconixAgent.Handlers;

/// <summary>
/// Routes incoming WebSocket messages to appropriate handlers and dispatches responses.
/// Called on the WebSocket receiving thread; the handlers post only their game actions to the main game thread.
/// </summary>
public sealed class MessageDispatcher
{
    private readonly PlayerCommandHandler _playerCommandHandler;
    private readonly RconCommandHandler _rconCommandHandler;
    private readonly ILogger _logger;

    public MessageDispatcher(
        PlayerCommandHandler playerCommandHandler,
        RconCommandHandler rconCommandHandler,
        ILogger logger)
    {
        _playerCommandHandler = playerCommandHandler;
        _rconCommandHandler = rconCommandHandler;
        _logger = logger;
    }

    public void Dispatch(AgentMessage message)
    {
        _logger.LogDebug("Received message ID: {MessageId}, Type: {Type} ({TypeCode}), Payload size: {Length} bytes",
            message.MessageId, message.Type, message.TypeCode, message.Payload.Length);

        switch (message.Type)
        {
            case MessageType.KickPlayer:
                _playerCommandHandler.HandleKickPlayer(message);
                break;
            case MessageType.GrantRole:
                _playerCommandHandler.HandleGrantRole(message);
                break;
            case MessageType.SetRconPassword:
                _rconCommandHandler.HandleSetRconPassword(message);
                break;
            default:
                _logger.LogWarning("No handler registered for message type {Type} ({TypeCode})", message.Type, message.TypeCode);
                break;
        }
    }
}
