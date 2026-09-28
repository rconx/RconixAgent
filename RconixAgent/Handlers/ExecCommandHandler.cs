using System;
using System.Text.Json;
using System.Threading.Tasks;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using Microsoft.Extensions.Logging;
using RconixAgent.Protocol;
using RconixAgent.Protocol.Models;

namespace RconixAgent.Handlers;

/// <summary>
/// Handles EXEC_COMMAND messages, dispatching them to the main game thread.
/// </summary>
public sealed class ExecCommandHandler
{
    private readonly BasePlugin _plugin;

    public ExecCommandHandler(BasePlugin plugin)
    {
        _plugin = plugin;
    }

    public async Task<AgentMessage?> ExecCommandAsync(AgentMessage message)
    {
        try
        {
            return await HandleExecCommandAsync(message).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _plugin.Logger.LogError(ex, "Error while processing {Type} message ID {MessageId}", message.Type, message.MessageId);
            return null;
        }
    }

    private async Task<AgentMessage?> HandleExecCommandAsync(AgentMessage message)
    {
        string commandToRun = string.Empty;

        try
        {
            var request = message.GetPayloadAsJson<ExecCommandRequest>();
            if (request != null && !string.IsNullOrWhiteSpace(request.Command))
            {
                commandToRun = request.Command;
            }
            else
            {
                commandToRun = message.GetPayloadAsString();
            }
        }
        catch
        {
            commandToRun = message.GetPayloadAsString();
        }

        if (string.IsNullOrWhiteSpace(commandToRun))
        {
            return AgentMessage.CreateJson(message.MessageId, MessageType.ExecCommand, new ExecCommandResponse
            {
                Success = false,
                Command = string.Empty,
                Error = "Command cannot be empty."
            });
        }

        _plugin.Logger.LogInformation("Executing console command via agent: {Command}", commandToRun);

        var tcs = new TaskCompletionSource<ExecCommandResponse>();

        // Game engine commands MUST execute on the server thread
        Server.NextFrame(() =>
        {
            try
            {
                Server.ExecuteCommand(commandToRun);
                tcs.TrySetResult(new ExecCommandResponse
                {
                    Success = true,
                    Command = commandToRun,
                    Output = $"Command '{commandToRun}' queued and executed successfully."
                });
            }
            catch (Exception ex)
            {
                _plugin.Logger.LogError(ex, "Failed to execute console command: {Command}", commandToRun);
                tcs.TrySetResult(new ExecCommandResponse
                {
                    Success = false,
                    Command = commandToRun,
                    Error = ex.Message
                });
            }
        });

        var response = await tcs.Task.ConfigureAwait(false);
        return AgentMessage.CreateJson(message.MessageId, MessageType.ExecCommand, response);
    }
}
