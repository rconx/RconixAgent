using RconixAgent.Protocol;
using RconixAgent.Protocol.Models;
using RconixAgent.Services;

namespace RconixAgent.Handlers;

/// <summary>
/// Handles SEND_CONSOLE_LOGS messages
/// </summary>
public sealed class ConsoleLogsHandler
{
    private readonly ConsoleLogService _consoleLogService;

    public ConsoleLogsHandler(ConsoleLogService consoleLogService)
    {
        _consoleLogService = consoleLogService;
    }

    public void HandleSendConsoleLogs(AgentMessage message)
    {
        SendConsoleLogsRequest? request = message.GetPayloadAsJsonSafe<SendConsoleLogsRequest>();
        if (request != null)
        {
            _consoleLogService?.RequestStreaming(request.Duration);
        }
    }
}
