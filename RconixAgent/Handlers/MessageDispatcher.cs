using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using RconixAgent.Protocol;

namespace RconixAgent.Handlers;

/// <summary>
/// Routes incoming WebSocket messages to appropriate handlers and dispatches responses.
/// </summary>
public sealed class MessageDispatcher
{
    private readonly ExecCommandHandler _execCommandHandler;
    private readonly FileCommandHandler _fileCommandHandler;
    private readonly ILogger _logger;

    public MessageDispatcher(
        ExecCommandHandler execCommandHandler,
        FileCommandHandler fileCommandHandler,
        ILogger logger)
    {
        _execCommandHandler = execCommandHandler;
        _fileCommandHandler = fileCommandHandler;
        _logger = logger;
    }

    public Task<AgentMessage?> DispatchAsync(AgentMessage message)
    {
        _logger.LogDebug("Received message ID: {MessageId}, Type: {Type} ({TypeCode}), Payload size: {Length} bytes",
            message.MessageId, message.Type, message.TypeCode, message.Payload.Length);

        switch (message.Type)
        {
            case MessageType.Report:
                _logger.LogDebug("Received REPORT response from server: {Body}", message.GetPayloadAsString());
                break;
            case MessageType.ExecCommand:
                return _execCommandHandler.ExecCommandAsync(message);
            case MessageType.ListFiles:
                return _fileCommandHandler.ListFilesAsync(message);
            case MessageType.ReadFile:
                return _fileCommandHandler.ReadFileAsync(message);
            default:
                _logger.LogWarning("No handler registered for message type {Type} ({TypeCode})", message.Type, message.TypeCode);
                break;
        }

        return Task.FromResult<AgentMessage?>(null);
    }
}
