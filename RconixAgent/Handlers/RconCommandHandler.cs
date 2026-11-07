using Microsoft.Extensions.Logging;
using RconixAgent.Config;
using RconixAgent.Game;
using RconixAgent.Protocol;
using RconixAgent.Protocol.Models;
using RconixAgent.Services;

namespace RconixAgent.Handlers;

/// <summary>
/// Handles SET_RCON_PASSWORD, which the panel sends to change rcon_password, and answers it with the same message ID.
/// Called on the WebSocket receiving thread, where requests are validated and refused; the convar write is posted to
/// the main game thread, which also logs it and queues the response, serialized in advance. The response goes to the
/// connection the request was received on; a write still queued once that connection is lost is dropped unanswered.
/// </summary>
public sealed class RconCommandHandler
{
    private const string RconPasswordConVar = "rcon_password";
    private const int MaxPasswordLength = 64;

    private static readonly byte[] SuccessResponse = Response(null);
    private static readonly byte[] ManagementDisabledResponse = Response("RCON server management is disabled in the agent config");
    private static readonly byte[] InvalidPasswordResponse =
        Response("The password must have at most 64 printable characters without spaces, quotes or semicolons");
    private static readonly byte[] WriteFailedResponse = Response("Failed to change rcon_password");

    private readonly AgentConfig _config;
    private readonly IGameServer _game;
    private readonly ILogger _logger;

    public RconCommandHandler(AgentConfig config, IGameServer game, ILogger logger)
    {
        _config = config;
        _game = game;
        _logger = logger;
    }

    public void HandleSetRconPassword(IAgentConnection connection, AgentMessage message)
    {
        if (!_config.RconServerManagementEnabled)
        {
            _logger.LogWarning("Refused to change rcon_password: RconServerManagementEnabled is off");
            Respond(connection, message, ManagementDisabledResponse);
            return;
        }

        string? password = message.GetPayloadAsJsonSafe<SetRconPasswordRequest>()?.Password;
        if (password == null || !IsValidPassword(password))
        {
            _logger.LogWarning("Refused to change rcon_password: the requested password is invalid");
            Respond(connection, message, InvalidPasswordResponse);
            return;
        }

        _game.RunOnGameThread(() => WritePassword(connection, message, password));
    }

    private static bool IsValidPassword(string password) =>
        password.Length <= MaxPasswordLength && password.All(IsAllowedCharacter);

    private static bool IsAllowedCharacter(char character) =>
        character >= '!' && character <= '~' && character is not ('"' or '\'' or ';');

    private void WritePassword(IAgentConnection connection, AgentMessage message, string password)
    {
        if (!connection.IsActive)
        {
            _logger.LogWarning("Did not change rcon_password: the connection that requested it was lost");
            return;
        }

        try
        {
            _game.SetConVar(RconPasswordConVar, password);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to change rcon_password");
            Respond(connection, message, WriteFailedResponse);
            return;
        }

        if (password.Length == 0)
        {
            _logger.LogInformation("rcon_password was cleared by the panel, RCON is off");
        }
        else
        {
            _logger.LogInformation("rcon_password was changed by the panel");
        }
        Respond(connection, message, SuccessResponse);
    }

    private static void Respond(IAgentConnection connection, AgentMessage request, byte[] response) =>
        connection.Send(new AgentMessage(request.MessageId, MessageType.SetRconPassword, response));

    private static byte[] Response(string? error) => AgentMessage
        .CreateJson(0, MessageType.SetRconPassword, new SetRconPasswordResponse { Success = error == null, Error = error })
        .Payload;
}
