using System.Globalization;
using CounterStrikeSharp.API.ValveConstants.Protobuf;
using Microsoft.Extensions.Logging;
using RconixAgent.Game;
using RconixAgent.Localization;
using RconixAgent.Protocol;
using RconixAgent.Protocol.Models;
using RconixAgent.Utils;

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

    private static readonly TimeSpan DefaultResponseTimeout = TimeSpan.FromSeconds(10);

    /// <summary>
    /// The messages that differ between a kick and a ban only by the action, kept apart as languages word them
    /// differently; each takes the name of the player.
    /// </summary>
    private sealed record ActionMessages(string Verb, string Bot, string Self, string Immune, string NotConnected,
        string Timeout, string Failed);

    private static readonly ActionMessages KickMessages = new("kick", Messages.KickBot, Messages.KickSelf,
        Messages.KickImmune, Messages.KickNotConnected, Messages.KickTimeout, Messages.KickFailed);

    private static readonly ActionMessages BanMessages = new("ban", Messages.BanBot, Messages.BanSelf,
        Messages.BanImmune, Messages.BanNotConnected, Messages.BanTimeout, Messages.BanFailed);

    private readonly IGameServer _game;
    private readonly IAgentRequestSender _requests;
    private readonly BannedPlayersCache _bannedPlayers;
    private readonly ILogger _logger;

    public PlayerModerationService(IGameServer game, IAgentRequestSender requests, BannedPlayersCache bannedPlayers,
        ILogger logger)
    {
        _game = game;
        _requests = requests;
        _bannedPlayers = bannedPlayers;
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
        if (!TryAuthorize(caller, target, KickPermission, KickMessages, reply, out ulong actorSteamId))
        {
            return Task.CompletedTask;
        }

        AdminKickPlayerRequest request = new()
        {
            ActorSteamId = actorSteamId,
            ActorNickname = caller?.Name,
            SteamId = PlayerUtils.ResolveSteamId(target),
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
    public Task Ban(GamePlayer? caller, GamePlayer target, long durationSeconds, string? reason, Action<string> reply) =>
        TryAuthorize(caller, target, BanPermission, BanMessages, reply, out ulong actorSteamId)
            ? BanAsync(caller, actorSteamId, PlayerUtils.ResolveSteamId(target), target.Name, durationSeconds, reason)
            : Task.CompletedTask;

    /// <summary>
    /// Asks the agent server to ban a player who is not on the server, by their SteamID64, with no nickname; kicks them
    /// should they have joined by the time the server answers.
    /// </summary>
    /// <inheritdoc cref="Ban(GamePlayer, GamePlayer, long, string, Action{string})"/>
    public Task BanAbsent(GamePlayer? caller, ulong steamId, long durationSeconds, string? reason, Action<string> reply)
    {
        return TryAuthorize(caller, steamId, Describe(null, steamId), BanPermission, BanMessages, reply, out ulong actorSteamId)
            ? BanAsync(caller, actorSteamId, steamId, nickname: null, durationSeconds, reason)
            : Task.CompletedTask;
    }

    private async Task KickAsync(ulong? callerSteamId, AdminKickPlayerRequest request)
    {
        string name = Describe(request.Nickname, request.SteamId);
        _logger.LogDebug("Asking Rconix to approve the kick of player {SteamId} requested by {Actor}", request.SteamId, request.ActorSteamId);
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
                Notify(callerSteamId, Messages.KickInvalidResponse, name);
                return;
            }

            if (!response.Success)
            {
                _logger.LogInformation("Rconix refused the kick of player {SteamId} requested by {Actor}", request.SteamId, request.ActorSteamId);
                Notify(callerSteamId, Messages.KickRefused, name);
                return;
            }

            await _game.RunOnGameThreadAsync(() =>
                RemovePlayer(callerSteamId, request.SteamId, request.ActorSteamId,
                    NetworkDisconnectionReason.NETWORK_DISCONNECT_KICKED, "Kicked", Messages.Kicked, Messages.KickTargetLeft, name))
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            HandleRequestFailure(ex, callerSteamId, KickMessages, request.SteamId, name);
        }
    }

    /// <param name="nickname">The nickname of the player, or null when they are not on the server.</param>
    private async Task BanAsync(GamePlayer? caller, ulong actorSteamId, ulong targetSteamId, string? nickname,
        long durationSeconds, string? reason)
    {
        ulong? callerSteamId = ToCallerId(caller, actorSteamId);
        bool wasOnServer = nickname != null;
        string name = Describe(nickname, targetSteamId);
        AdminBanPlayerRequest request = new()
        {
            ActorSteamId = actorSteamId,
            ActorNickname = caller?.Name,
            SteamId = targetSteamId,
            Nickname = nickname,
            DurationSeconds = durationSeconds,
            Reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim()
        };
        _logger.LogDebug("Asking Rconix to approve the ban of player {SteamId} for {Seconds}s requested by {Actor}",
            targetSteamId, durationSeconds, actorSteamId);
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
                Notify(callerSteamId, Messages.BanInvalidResponse, name);
                return;
            }

            if (!response.Success)
            {
                _logger.LogInformation("Rconix refused the ban of player {SteamId} requested by {Actor}: {Error}",
                    request.SteamId, request.ActorSteamId, response.Error);
                Notify(callerSteamId, BanErrorMessage(response.Error), name);
                return;
            }

            _bannedPlayers.Add(request.SteamId, response.ExpiresAt);

            bool permanent = request.DurationSeconds <= 0;
            string banned = permanent ? Messages.BannedPermanently : Messages.Banned;
            string bannedAfterLeaving = permanent ? Messages.BannedPermanentlyAfterLeaving : Messages.BannedAfterLeaving;
            await _game.RunOnGameThreadAsync(() =>
                RemovePlayer(callerSteamId, request.SteamId, request.ActorSteamId,
                    NetworkDisconnectionReason.NETWORK_DISCONNECT_KICKBANADDED, "Banned", banned,
                    wasOnServer ? bannedAfterLeaving : banned, name, request.DurationSeconds))
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            HandleRequestFailure(ex, callerSteamId, BanMessages, request.SteamId, name);
        }
    }

    /// <summary>
    /// Kicks the player approved by the agent server, if they are still on the server. Runs on the main game thread.
    /// </summary>
    /// <param name="removedMessage">The key of the message telling the caller the player was removed.</param>
    /// <param name="goneMessage">The key of the message telling the caller the player had already left.</param>
    /// <param name="durationSeconds">The length of a ban, given to the messages in short after the player's name.</param>
    private void RemovePlayer(ulong? callerSteamId, ulong targetSteamId, ulong actorSteamId,
        NetworkDisconnectionReason reason, string action, string removedMessage, string goneMessage, string name,
        long durationSeconds = 0)
    {
        GamePlayer? player = _game.FindPlayer(targetSteamId);
        if (player == null)
        {
            _logger.LogInformation("{Action} player {SteamId} at the request of {Actor}; the player had already left",
                action, targetSteamId, actorSteamId);
            NotifyNow(callerSteamId, goneMessage, name, durationSeconds);
            return;
        }

        _game.KickPlayer(player.Slot, reason);
        _logger.LogInformation("{Action} player {SteamId} at the request of {Actor}", action, targetSteamId, actorSteamId);
        NotifyNow(callerSteamId, removedMessage, name, durationSeconds);
    }

    private void HandleRequestFailure(Exception ex, ulong? callerSteamId, ActionMessages messages, ulong targetSteamId,
        string name)
    {
        string verb = messages.Verb;
        switch (ex)
        {
            case AgentNotConnectedException:
                _logger.LogWarning("Did not {Verb} player {SteamId}: the agent is not connected to Rconix", verb, targetSteamId);
                Notify(callerSteamId, messages.NotConnected, name);
                break;
            case TimeoutException:
                _logger.LogWarning("Did not {Verb} player {SteamId}: Rconix did not respond within {Seconds}s",
                    verb, targetSteamId, ResponseTimeout.TotalSeconds);
                Notify(callerSteamId, messages.Timeout, name);
                break;
            default:
                _logger.LogError(ex, "Failed to {Verb} player {SteamId}", verb, targetSteamId);
                Notify(callerSteamId, messages.Failed, name);
                break;
        }
    }

    private bool TryAuthorize(GamePlayer? caller, GamePlayer target, string permission, ActionMessages messages,
        Action<string> reply, out ulong actorSteamId)
    {
        if (!TryGetActor(caller, permission, reply, out actorSteamId))
        {
            return false;
        }

        if (target.IsBot)
        {
            reply(_game.Chat(caller?.Slot, messages.Bot));
            return false;
        }

        return CanTarget(caller, actorSteamId, PlayerUtils.ResolveSteamId(target), Describe(target), messages, reply);
    }

    private bool TryAuthorize(GamePlayer? caller, ulong targetSteamId, string targetName, string permission,
        ActionMessages messages, Action<string> reply, out ulong actorSteamId) =>
        TryGetActor(caller, permission, reply, out actorSteamId) &&
        CanTarget(caller, actorSteamId, targetSteamId, targetName, messages, reply);

    /// <summary>
    /// Whether the caller may target the player: anyone but themselves, and only players whose immunity is not higher;
    /// the server console may target anyone.
    /// </summary>
    private bool CanTarget(GamePlayer? caller, ulong actorSteamId, ulong targetSteamId, string targetName,
        ActionMessages messages, Action<string> reply)
    {
        if (caller == null)
        {
            return true;
        }

        if (targetSteamId == actorSteamId)
        {
            reply(_game.Chat(caller.Slot, messages.Self));
            return false;
        }

        if (!_game.CanTarget(actorSteamId, targetSteamId))
        {
            reply(_game.Chat(caller.Slot, messages.Immune, targetName));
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
            reply(_game.Chat(caller.Slot, Messages.NotVerified));
            return false;
        }

        if (!_game.HasPermission(authorized, permission))
        {
            reply(_game.Chat(caller.Slot, Messages.NoPermission));
            return false;
        }

        actorSteamId = authorized;
        return true;
    }

    /// <summary>
    /// Names a player in replies as "Nickname (SteamID64)", so that admins can tell players apart and target them
    /// by SteamID64; only the SteamID64 when the nickname is unknown, as for a player who is not on the server.
    /// </summary>
    public static string Describe(string? nickname, ulong steamId) =>
        nickname == null
            ? steamId.ToString(CultureInfo.InvariantCulture)
            : string.Create(CultureInfo.InvariantCulture, $"{nickname} ({steamId})");

    /// <inheritdoc cref="Describe(string, ulong)"/>
    public static string Describe(GamePlayer player) => Describe(player.Name, PlayerUtils.ResolveSteamId(player));

    private static ulong? ToCallerId(GamePlayer? caller, ulong actorSteamId) => caller == null ? null : actorSteamId;

    /// <summary>
    /// Tells the caller, from any thread, the outcome of their request: in chat, or in the server console.
    /// </summary>
    /// <param name="key">The key of the message, which takes the name of the player.</param>
    private void Notify(ulong? callerSteamId, string key, string name) =>
        _game.RunOnGameThread(() => NotifyNow(callerSteamId, key, name));

    /// <summary>
    /// Tells the caller the outcome of their request in their language. Runs on the main game thread.
    /// </summary>
    /// <param name="key">The key of the message, which takes the name of the player, then the duration of a ban.</param>
    private void NotifyNow(ulong? callerSteamId, string key, string name, long durationSeconds = 0)
    {
        try
        {
            if (callerSteamId is not ulong steamId)
            {
                _game.PrintToServerConsole(_game.Chat(null, key, name, _game.ShortDuration(null, durationSeconds)));
                return;
            }

            GamePlayer? caller = _game.FindPlayer(steamId);
            if (caller != null)
            {
                _game.PrintToChat(caller.Slot,
                    _game.Chat(caller.Slot, key, name, _game.ShortDuration(caller.Slot, durationSeconds)));
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to tell the admin {SteamId} the outcome of their request", callerSteamId);
        }
    }

    private static string BanErrorMessage(string? error) => error switch
    {
        BanPlayerError.AlreadyBanned => Messages.BanAlreadyBanned,
        BanPlayerError.ReasonTooLong => Messages.BanReasonTooLong,
        BanPlayerError.InvalidDuration => Messages.BanInvalidDuration,
        _ => Messages.BanRefused
    };
}
