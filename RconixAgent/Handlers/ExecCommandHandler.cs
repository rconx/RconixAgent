using System;
using System.Text.Json;
using System.Threading.Tasks;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using Microsoft.Extensions.Logging;
using RconixAgent.Protocol;
using RconixAgent.Protocol.Models;
using RconixAgent.Services;
using RconixAgent.Config;

namespace RconixAgent.Handlers;

/// <summary>
/// Handles EXEC_COMMAND messages, dispatching them to the main game thread.
/// </summary>
public sealed class ExecCommandHandler
{
    private readonly BasePlugin _plugin;
    private readonly AgentConfig _config;
    private readonly AgentWebSocketClient _wsClient;

    public ExecCommandHandler(BasePlugin plugin, AgentConfig config, AgentWebSocketClient wsClient)
    {
        _plugin = plugin;
        _config = config;
        _wsClient = wsClient;
    }

    public void HandleExecCommand(AgentMessage message)
    {
        string? commandToRun = message.GetPayloadAsJsonSafe<ExecCommandRequest>()?.Command;
        if (string.IsNullOrWhiteSpace(commandToRun))
        {
            AgentMessage response = AgentMessage.CreateJson(message.MessageId, MessageType.ExecCommand, new ExecCommandResponse
            {
                Success = false,
                Error = "Command cannot be empty."
            });
            _ = _wsClient.SendAsync(response);
            return;
        }

        if (!_config.AllowRemoteExec)
        {
            _plugin.Logger.LogWarning("Do not execute remote commands because remote execution is disabled in plugin config: {Command}", commandToRun);
            AgentMessage response = AgentMessage.CreateJson(message.MessageId, MessageType.ExecCommand, new ExecCommandResponse
            {
                Success = false,
                Error = "Remote command execution is disabled."
            });
            _ = _wsClient.SendAsync(response);
            return;
        }

        _plugin.Logger.LogInformation("Executing console command via agent: {Command}", commandToRun);

        // Game engine commands MUST execute on the server thread
        Server.NextFrame(() =>
        {
            ExecCommandResponse response;
            try
            {
                Server.ExecuteCommand(commandToRun);
                response = new ExecCommandResponse
                {
                    Success = true
                };
            }
            catch (Exception ex)
            {
                _plugin.Logger.LogError(ex, "Failed to execute console command: {Command}", commandToRun);

                string errMessage = ex.Message;
                response = new ExecCommandResponse
                {
                    Success = false,
                    Error = errMessage.Length > 200 ? errMessage[..200] : errMessage
                };
            }

            _ = _wsClient.SendAsync(AgentMessage.CreateJson(message.MessageId, MessageType.ExecCommand, response));
        });
    }
}
