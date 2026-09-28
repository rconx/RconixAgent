using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using RconixAgent.Protocol;

namespace RconixAgent.Handlers;

/// <summary>
/// Routes incoming WebSocket messages to appropriate handlers and dispatches responses.
/// </summary>
public sealed class MessageDispatcher
{
    private readonly List<IIncomingMessageHandler> _handlers = new();
    private readonly ILogger _logger;

    public MessageDispatcher(ILogger logger)
    {
        _logger = logger;
    }

    public void RegisterHandler(IIncomingMessageHandler handler)
    {
        _handlers.Add(handler);
    }

    public async Task<AgentMessage?> DispatchAsync(AgentMessage message)
    {
        _logger.LogDebug("Received message ID: {MessageId}, Type: {Type} ({TypeCode}), Payload size: {Length} bytes",
            message.MessageId, message.Type, message.TypeCode, message.Payload.Length);

        // Check if there is a handler for this message type
        foreach (var handler in _handlers)
        {
            if (handler.CanHandle(message.Type))
            {
                try
                {
                    return await handler.HandleAsync(message).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error while processing message ID {MessageId} with handler {HandlerType}",
                        message.MessageId, handler.GetType().Name);
                    return null;
                }
            }
        }

        // Handle known server responses that don't need reply
        switch (message.Type)
        {
            case MessageType.ConnectResponse:
                _logger.LogInformation("Received CONNECT_RESPONSE from server: {Body}", message.GetPayloadAsString());
                break;
            case MessageType.ReportResponse:
                _logger.LogDebug("Received REPORT_RESPONSE from server: {Body}", message.GetPayloadAsString());
                break;
            default:
                _logger.LogWarning("No handler registered for message type {Type} ({TypeCode})", message.Type, message.TypeCode);
                break;
        }

        return null;
    }
}
