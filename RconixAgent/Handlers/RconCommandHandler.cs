using Microsoft.Extensions.Logging;
using RconixAgent.Config;
using RconixAgent.Game;
using RconixAgent.Protocol;
using RconixAgent.Protocol.Models;

namespace RconixAgent.Handlers;

/// <summary>
/// Handles SET_RCON_PASSWORD, which the panel sends to change rcon_password, and answers it with the same message ID.
/// Called on the WebSocket receiving thread, where requests are validated and refused; the convar write is posted to
/// the main game thread, which also logs it and queues the response, serialized in advance.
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
    private readonly Action<AgentMessage> _send;
    private readonly ILogger _logger;

    public RconCommandHandler(AgentConfig config, IGameServer game, Action<AgentMessage> send, ILogger logger)
    {
        _config = config;
        _game = game;
        _send = send;
        _logger = logger;
    }

    public void HandleSetRconPassword(AgentMessage message)
    {
        if (!_config.RconServerManagementEnabled)
        {
            _logger.LogWarning("Refused to change rcon_password: RconServerManagementEnabled is off");
            Respond(message, ManagementDisabledResponse);
            return;
        }

        string? password = message.GetPayloadAsJsonSafe<SetRconPasswordRequest>()?.Password;
        if (password == null || !IsValidPassword(password))
        {
            _logger.LogWarning("Refused to change rcon_password: the requested password is invalid");
            Respond(message, InvalidPasswordResponse);
            return;
        }

        _game.RunOnGameThread(() => WritePassword(message, password));
    }

    private static bool IsValidPassword(string password) =>
        password.Length <= MaxPasswordLength && password.All(IsAllowedCharacter);

    private static bool IsAllowedCharacter(char character) =>
        character >= '!' && character <= '~' && character is not ('"' or '\'' or ';');

    private void WritePassword(AgentMessage message, string password)
    {
        try
        {
            _game.SetConVar(RconPasswordConVar, password);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to change rcon_password");
            Respond(message, WriteFailedResponse);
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
        Respond(message, SuccessResponse);
    }

    private void Respond(AgentMessage request, byte[] response) =>
        _send(new AgentMessage(request.MessageId, MessageType.SetRconPassword, response));

    private static byte[] Response(string? error) => AgentMessage
        .CreateJson(0, MessageType.SetRconPassword, new SetRconPasswordResponse { Success = error == null, Error = error })
        .Payload;
}
