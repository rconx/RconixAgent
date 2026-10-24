using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using RconixAgent.Protocol;
using RconixAgent.Protocol.Models;
using RconixAgent.Services;

namespace RconixAgent.Handlers;

/// <summary>
/// Routes incoming WebSocket messages to appropriate handlers and dispatches responses.
/// </summary>
public sealed class MessageDispatcher
{
    private readonly ExecCommandHandler _execCommandHandler;
    private readonly FileCommandHandler _fileCommandHandler;
    private readonly ConsoleLogsHandler _consoleLogsHandler;
    private readonly ILogger _logger;

    public MessageDispatcher(
        ExecCommandHandler execCommandHandler,
        FileCommandHandler fileCommandHandler,
        ConsoleLogsHandler consoleLogHandler,
        ILogger logger)
    {
        _execCommandHandler = execCommandHandler;
        _fileCommandHandler = fileCommandHandler;
        _consoleLogsHandler = consoleLogHandler;
        _logger = logger;
    }

    public void Dispatch(AgentMessage message)
    {
        _logger.LogDebug("Received message ID: {MessageId}, Type: {Type} ({TypeCode}), Payload size: {Length} bytes",
            message.MessageId, message.Type, message.TypeCode, message.Payload.Length);

        switch (message.Type)
        {
            case MessageType.SendConsoleLogs:
                _consoleLogsHandler.HandleSendConsoleLogs(message);
                break;
            case MessageType.Report:
                _logger.LogDebug("Received REPORT response from server: {Body}", message.GetPayloadAsString());
                break;
            case MessageType.ExecCommand:
                _execCommandHandler.HandleExecCommand(message);
                break;
            case MessageType.ListFiles:
                _fileCommandHandler.HandleListFiles(message);
                break;
            case MessageType.ReadFile:
                _fileCommandHandler.HandleReadFile(message);
                break;
            default:
                _logger.LogWarning("No handler registered for message type {Type} ({TypeCode})", message.Type, message.TypeCode);
                break;
        }
    }
}
