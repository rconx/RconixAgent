using System.Globalization;
using CounterStrikeSharp.API.ValveConstants.Protobuf;
using Microsoft.Extensions.Logging;
using RconixAgent.Game;
using RconixAgent.Protocol;
using RconixAgent.Protocol.Models;
using RconixAgent.Utils;
using static CounterStrikeSharp.API.Modules.Utils.ChatColors;

namespace RconixAgent.Services;

/// <summary>
/// Kicks and bans players on behalf of admins. The agent server records every kick and ban: it is asked first, and the
/// player is removed from the game only once it has answered with success. Kick and Ban are called on the main game
/// thread, where the caller is checked; the request runs on background threads, and the outcome is applied and
/// reported to the caller on the main game thread.
/// </summary>
public sealed class PlayerModerationService
{
    public const string KickPermission = "@css/kick";
    public const string BanPermission = "@css/ban";

    /// <summary>
    /// Starts every reply; the leading space makes the game render the color that follows it.
    /// </summary>
    public static readonly string Prefix = $" {LightBlue}[Rconix]{Default} ";

    private static readonly TimeSpan DefaultResponseTimeout = TimeSpan.FromSeconds(10);

    private readonly IGameServer _game;
    private readonly IAgentRequestSender _requests;
    private readonly ILogger _logger;

    public PlayerModerationService(IGameServer game, IAgentRequestSender requests, ILogger logger)
    {
        _game = game;
        _requests = requests;
        _logger = logger;
    }

    /// <summary>
    /// How long the agent server has to answer a kick or ban. Only tests change it.
    /// </summary>
    internal TimeSpan ResponseTimeout { get; set; } = DefaultResponseTimeout;

    /// <summary>
    /// Whether the caller may use a command that requires the permission flag; the server console always may.
    /// Tells the caller why not otherwise.
    /// </summary>
    public bool CheckPermission(GamePlayer? caller, string permission, Action<string> reply) =>
        TryGetActor(caller, permission, reply, out _);

    /// <summary>
    /// Asks the agent server to approve kicking the player, then kicks them.
    /// </summary>
    /// <returns>A task that completes once the kick has been handled, which never fails; a completed task if the
    /// caller may not kick the player, which they have been told.</returns>
    public Task Kick(GamePlayer? caller, GamePlayer target, Action<string> reply)
    {
        if (!TryAuthorize(caller, target, KickPermission, "kick", reply, out ulong actorSteamId, out ulong targetSteamId))
        {
            return Task.CompletedTask;
        }

        AdminKickPlayerRequest request = new()
        {
            ActorSteamId = actorSteamId,
            ActorNickname = caller?.Name,
            SteamId = targetSteamId,
            Nickname = target.Name
        };
        return KickAsync(ToCallerId(caller, actorSteamId), request);
    }

    /// <summary>
    /// Asks the agent server to ban the player, then kicks them.
    /// </summary>
    /// <param name="durationSeconds">How long the ban lasts; 0 bans the player permanently.</param>
    /// <returns>A task that completes once the ban has been handled, which never fails; a completed task if the
    /// caller may not ban the player, which they have been told.</returns>
    public Task Ban(GamePlayer? caller, GamePlayer target, long durationSeconds, string? reason, Action<string> reply)
    {
        if (!TryAuthorize(caller, target, BanPermission, "ban", reply, out ulong actorSteamId, out ulong targetSteamId))
        {
            return Task.CompletedTask;
        }

        AdminBanPlayerRequest request = new()
        {
            ActorSteamId = actorSteamId,
            ActorNickname = caller?.Name,
            SteamId = targetSteamId,
            Nickname = target.Name,
            DurationSeconds = durationSeconds,
            Reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim()
        };
        return BanAsync(ToCallerId(caller, actorSteamId), request);
    }

    private async Task KickAsync(ulong? callerSteamId, AdminKickPlayerRequest request)
    {
        string name = request.Nickname;
        try
        {
            AgentMessage message = await _requests
                .RequestAsync(MessageType.AdminKickPlayer, request, ResponseTimeout)
                .ConfigureAwait(false);
            AdminKickPlayerResponse? response = message.Type == MessageType.AdminKickPlayer
                ? message.GetPayloadAsJsonSafe<AdminKickPlayerResponse>()
                : null;
            if (response == null)
            {
                _logger.LogWarning("Received invalid ADMIN_KICK_PLAYER response of type {Type} ({TypeCode}): {Body}",
                    message.Type, message.TypeCode, message.GetPayloadAsString());
                Notify(callerSteamId, $"{Prefix}{LightRed}Could not kick {Gold}{name}{LightRed}: Rconix sent an invalid response.");
                return;
            }

            if (!response.Success)
            {
                _logger.LogInformation("Rconix refused the kick of player {SteamId} requested by {Actor}", request.SteamId, request.ActorSteamId);
                Notify(callerSteamId, $"{Prefix}{LightRed}Could not kick {Gold}{name}{LightRed}: Rconix refused the kick.");
                return;
            }

            await _game.RunOnGameThreadAsync(() =>
                RemovePlayer(callerSteamId, request.SteamId, request.ActorSteamId,
                    NetworkDisconnectionReason.NETWORK_DISCONNECT_KICKED, "Kicked", $"{Prefix}{Green}Kicked {Gold}{name}{Green}.",
                    $"{Prefix}{Gold}{name}{Default} left the server before they could be kicked."))
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            HandleRequestFailure(ex, callerSteamId, "kick", request.SteamId, name);
        }
    }

    private async Task BanAsync(ulong? callerSteamId, AdminBanPlayerRequest request)
    {
        string name = request.Nickname;
        try
        {
            AgentMessage message = await _requests
                .RequestAsync(MessageType.AdminBanPlayer, request, ResponseTimeout)
                .ConfigureAwait(false);
            AdminBanPlayerResponse? response = message.Type == MessageType.AdminBanPlayer
                ? message.GetPayloadAsJsonSafe<AdminBanPlayerResponse>()
                : null;
            if (response == null)
            {
                _logger.LogWarning("Received invalid ADMIN_BAN_PLAYER response of type {Type} ({TypeCode}): {Body}",
                    message.Type, message.TypeCode, message.GetPayloadAsString());
                Notify(callerSteamId, $"{Prefix}{LightRed}Could not ban {Gold}{name}{LightRed}: Rconix sent an invalid response.");
                return;
            }

            if (!response.Success)
            {
                _logger.LogInformation("Rconix refused the ban of player {SteamId} requested by {Actor}: {Error}",
                    request.SteamId, request.ActorSteamId, response.Error);
                Notify(callerSteamId, $"{Prefix}{LightRed}Could not ban {Gold}{name}{LightRed}: {DescribeBanError(response.Error)}");
                return;
            }

            string duration = FormatBanDuration(request.DurationSeconds);
            await _game.RunOnGameThreadAsync(() =>
                RemovePlayer(callerSteamId, request.SteamId, request.ActorSteamId,
                    NetworkDisconnectionReason.NETWORK_DISCONNECT_KICKBANADDED, "Banned", $"{Prefix}{Green}Banned {Gold}{name}{Green} {duration}.",
                    $"{Prefix}{Green}Banned {Gold}{name}{Green} {duration}; they had already left the server."))
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            HandleRequestFailure(ex, callerSteamId, "ban", request.SteamId, name);
        }
    }

    /// <summary>
    /// Kicks the player approved by the agent server, if they are still on the server. Runs on the main game thread.
    /// </summary>
    private void RemovePlayer(ulong? callerSteamId, ulong targetSteamId, ulong actorSteamId,
        NetworkDisconnectionReason reason, string action, string removedMessage, string goneMessage)
    {
        GamePlayer? player = _game.FindPlayer(targetSteamId);
        if (player == null)
        {
            _logger.LogInformation("{Action} player {SteamId} at the request of {Actor}; the player had already left",
                action, targetSteamId, actorSteamId);
            NotifyNow(callerSteamId, goneMessage);
            return;
        }

        _game.KickPlayer(player.Slot, reason);
        _logger.LogInformation("{Action} player {SteamId} at the request of {Actor}", action, targetSteamId, actorSteamId);
        NotifyNow(callerSteamId, removedMessage);
    }

    private void HandleRequestFailure(Exception ex, ulong? callerSteamId, string verb, ulong targetSteamId, string name)
    {
        switch (ex)
        {
            case AgentNotConnectedException:
                _logger.LogWarning("Did not {Verb} player {SteamId}: the agent is not connected to Rconix", verb, targetSteamId);
                Notify(callerSteamId, $"{Prefix}{LightRed}Could not {verb} {Gold}{name}{LightRed}: the server is not connected to Rconix. Try again later.");
                break;
            case TimeoutException:
                _logger.LogWarning("Did not {Verb} player {SteamId}: Rconix did not respond within {Seconds}s",
                    verb, targetSteamId, ResponseTimeout.TotalSeconds);
                Notify(callerSteamId, $"{Prefix}{LightRed}Could not {verb} {Gold}{name}{LightRed}: Rconix did not respond. Try again later.");
                break;
            default:
                _logger.LogError(ex, "Failed to {Verb} player {SteamId}", verb, targetSteamId);
                Notify(callerSteamId, $"{Prefix}{LightRed}Could not {verb} {Gold}{name}{LightRed}: an error occurred.");
                break;
        }
    }

    private bool TryAuthorize(GamePlayer? caller, GamePlayer target, string permission, string verb,
        Action<string> reply, out ulong actorSteamId, out ulong targetSteamId)
    {
        targetSteamId = 0;
        if (!TryGetActor(caller, permission, reply, out actorSteamId))
        {
            return false;
        }

        if (target.IsBot)
        {
            reply($"{Prefix}{LightRed}You cannot {verb} a bot.");
            return false;
        }

        targetSteamId = PlayerUtils.ResolveSteamId(target);
        if (caller == null)
        {
            return true;
        }

        if (targetSteamId == actorSteamId)
        {
            reply($"{Prefix}{LightRed}You cannot {verb} yourself.");
            return false;
        }

        if (!_game.CanTarget(actorSteamId, targetSteamId))
        {
            reply($"{Prefix}{LightRed}You cannot {verb} {Gold}{target.Name}{LightRed}: their immunity is higher than yours.");
            return false;
        }

        return true;
    }

    /// <summary>
    /// Resolves the SteamID64 reported to the agent server as the actor: the caller's, once Steam has authorized it,
    /// or 0 for the server console.
    /// </summary>
    private bool TryGetActor(GamePlayer? caller, string permission, Action<string> reply, out ulong actorSteamId)
    {
        actorSteamId = 0;
        if (caller == null)
        {
            return true;
        }

        // The SteamID the client reports can be spoofed until Steam has authorized it
        if (caller.AuthorizedSteamId is not ulong authorized)
        {
            reply($"{Prefix}{LightRed}Your Steam ID has not been verified yet. Try again in a moment.");
            return false;
        }

        if (!_game.HasPermission(authorized, permission))
        {
            reply($"{Prefix}{LightRed}You do not have permission to use this command.");
            return false;
        }

        actorSteamId = authorized;
        return true;
    }

    private static ulong? ToCallerId(GamePlayer? caller, ulong actorSteamId) => caller == null ? null : actorSteamId;

    /// <summary>
    /// Tells the caller, from any thread, the outcome of their request: in chat, or in the server console.
    /// </summary>
    private void Notify(ulong? callerSteamId, string message) => _game.RunOnGameThread(() => NotifyNow(callerSteamId, message));

    private void NotifyNow(ulong? callerSteamId, string message)
    {
        try
        {
            if (callerSteamId is not ulong steamId)
            {
                _game.PrintToServerConsole(message);
                return;
            }

            GamePlayer? caller = _game.FindPlayer(steamId);
            if (caller != null)
            {
                _game.PrintToChat(caller.Slot, message);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to tell the admin {SteamId} the outcome of their request", callerSteamId);
        }
    }

    private static string DescribeBanError(string? error) => error switch
    {
        BanPlayerError.AlreadyBanned => "they are already banned.",
        BanPlayerError.ReasonTooLong => "the reason is too long.",
        BanPlayerError.InvalidDuration => "the duration is invalid.",
        _ => "Rconix failed to ban them."
    };

    /// <summary>
    /// Describes a ban duration as "permanently" or "for 1mo 1d 2h 30m", a month being 30 days.
    /// </summary>
    internal static string FormatBanDuration(long durationSeconds)
    {
        if (durationSeconds <= 0)
        {
            return "permanently";
        }

        TimeSpan duration = TimeSpan.FromSeconds(durationSeconds);
        List<string> parts = [];
        int months = duration.Days / 30;
        int days = duration.Days % 30;
        if (months > 0)
        {
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"{months}mo"));
        }
        if (days > 0)
        {
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"{days}d"));
        }
        if (duration.Hours > 0)
        {
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"{duration.Hours}h"));
        }
        if (duration.Minutes > 0)
        {
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"{duration.Minutes}m"));
        }
        if (duration.Seconds > 0)
        {
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"{duration.Seconds}s"));
        }
        return "for " + string.Join(' ', parts);
    }
}
