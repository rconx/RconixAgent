using CounterStrikeSharp.API;
using Microsoft.Extensions.Logging;
using RconixAgent.Config;
using RconixAgent.Protocol;
using RconixAgent.Protocol.Models;
using RconixAgent.Services;

namespace RconixAgent.Handlers;

/// <summary>
/// Handles SET_RCON_PASSWORD, which the panel sends to change rcon_password, and answers it with the same message ID.
/// </summary>
public sealed class RconCommandHandler
{
    internal const int MaxPasswordLength = 64;
    internal const string ManagementDisabledError = "RCON server management is disabled in the agent config";
    internal const string InvalidPasswordError =
        "The password must have at most 64 printable characters without spaces, quotes or semicolons";
    internal const string WriteFailedError = "Failed to change rcon_password";

    private readonly AgentConfig _config;
    private readonly IRconPassword _rconPassword;
    private readonly Action<AgentMessage> _send;
    private readonly ILogger _logger;
    private readonly Action<Action> _runOnMainThread;

    public RconCommandHandler(AgentConfig config, IRconPassword rconPassword, Action<AgentMessage> send, ILogger logger)
        : this(config, rconPassword, send, logger, Server.NextWorldUpdate)
    {
    }

    internal RconCommandHandler(AgentConfig config, IRconPassword rconPassword, Action<AgentMessage> send,
        ILogger logger, Action<Action> runOnMainThread)
    {
        _config = config;
        _rconPassword = rconPassword;
        _send = send;
        _logger = logger;
        _runOnMainThread = runOnMainThread;
    }

    public void HandleSetRconPassword(AgentMessage message)
    {
        if (!_config.RconServerManagementEnabled)
        {
            _logger.LogWarning("Refused to change rcon_password: RconServerManagementEnabled is off");
            Respond(message, ManagementDisabledError);
            return;
        }

        string? password = message.GetPayloadAsJsonSafe<SetRconPasswordRequest>()?.Password;
        if (password == null || !IsValidPassword(password))
        {
            _logger.LogWarning("Refused to change rcon_password: the requested password is invalid");
            Respond(message, InvalidPasswordError);
            return;
        }

        // Convars must be written on the main game thread
        _runOnMainThread(() => WritePassword(message, password));
    }

    internal static bool IsValidPassword(string password) =>
        password.Length <= MaxPasswordLength && password.All(IsAllowedCharacter);

    private static bool IsAllowedCharacter(char character) =>
        character >= '!' && character <= '~' && character is not ('"' or '\'' or ';');

    private void WritePassword(AgentMessage message, string password)
    {
        try
        {
            _rconPassword.Write(password);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to change rcon_password");
            Respond(message, WriteFailedError);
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
        Respond(message, null);
    }

    private void Respond(AgentMessage request, string? error)
    {
        SetRconPasswordResponse response = new() { Success = error == null, Error = error };
        _send(AgentMessage.CreateJson(request.MessageId, MessageType.SetRconPassword, response));
    }
}
