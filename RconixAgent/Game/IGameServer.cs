using System.Globalization;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.ValveConstants.Protobuf;
using RconixAgent.Protocol.Models;

namespace RconixAgent.Game;

/// <summary>
/// The game server as the agent sees it: the only access to CounterStrikeSharp's game API, so that the rest of the
/// agent can run without a game server. Except for <see cref="RunOnGameThread"/>, members must be used on the main
/// game thread, where the events are raised as well.
/// </summary>
public interface IGameServer
{
    /// <summary>
    /// Raised at the start of every tick.
    /// </summary>
    event EventHandler<TickEventArgs>? Tick;

    /// <summary>
    /// Raised before the entities think on a tick.
    /// </summary>
    event EventHandler<TickEventArgs>? EntityThinkStarted;

    /// <summary>
    /// Raised after the entities have thought on a tick.
    /// </summary>
    event EventHandler<TickEventArgs>? EntityThinkEnded;

    /// <summary>
    /// Raised when the server enters or leaves hibernation.
    /// </summary>
    event EventHandler<HibernationChangedEventArgs>? HibernationChanged;

    /// <summary>
    /// Raised once a map has loaded.
    /// </summary>
    event EventHandler<MapStartedEventArgs>? MapStarted;

    /// <summary>
    /// Raised once a player has fully connected.
    /// </summary>
    event EventHandler<PlayerConnectedEventArgs>? PlayerConnected;

    /// <summary>
    /// Raised once Steam has authorized the SteamID of a player, which may be before or after they have fully
    /// connected.
    /// </summary>
    event EventHandler<PlayerAuthorizedEventArgs>? PlayerAuthorized;

    event EventHandler<PlayerDisconnectedEventArgs>? PlayerDisconnected;

    event EventHandler<PlayerChatEventArgs>? PlayerChatted;

    event EventHandler? RoundStarted;

    /// <summary>
    /// Raised when the server is about to shut down or restart.
    /// </summary>
    event EventHandler<ServerShuttingDownEventArgs>? ShuttingDown;

    /// <summary>
    /// Raised before the server shuts down after a fatal error, i.e. crashes.
    /// </summary>
    event EventHandler? FatalShutdownStarted;


    string CounterStrikeSharpVersion { get; }

    string GameDirectory { get; }

    string? MapName { get; }

    int MaxPlayers { get; }

    /// <summary>
    /// Runs the action on the main game thread on the next world update, including during hibernation.
    /// May be called from any thread.
    /// </summary>
    void RunOnGameThread(Action action);

    /// <summary>
    /// Returns the value of a convar, or null if there is no such convar.
    /// </summary>
    string? GetConVar(string name);

    /// <summary>
    /// Returns the value of an integer convar, or null if there is no such convar.
    /// </summary>
    int? GetIntConVar(string name);

    /// <summary>
    /// Sets the value of a convar; throws if there is no such convar.
    /// </summary>
    void SetConVar(string name, string value);

    IReadOnlyList<GamePlayer> GetPlayers();

    /// <summary>
    /// Returns the player with the SteamID64, or null if they are not on the server.
    /// </summary>
    GamePlayer? FindPlayer(ulong steamId);

    void KickPlayer(int slot, NetworkDisconnectionReason reason);

    /// <summary>
    /// Registers a console command; a command named css_&lt;name&gt; is also issued by typing !&lt;name&gt; or
    /// /&lt;name&gt; in chat. The handler runs on the main game thread. Its replies may contain chat colors, which are
    /// removed when the command was issued from a console.
    /// </summary>
    void RegisterCommand(string name, string description, Action<GameCommand> handler);

    /// <summary>
    /// Registers a listener for chat messages, called on the main game thread before the message is shown, with the
    /// player's slot and the message. Returning true hides the message from everyone and stops it from being handled
    /// further, e.g. as a chat command.
    /// </summary>
    void RegisterChatListener(Func<int, string, bool> listener);

    /// <summary>
    /// Whether the player has the admin permission flag, directly, through a group or through @css/root.
    /// </summary>
    bool HasPermission(ulong steamId, string flag);

    /// <summary>
    /// Whether the caller's immunity allows them to target the player.
    /// </summary>
    bool CanTarget(ulong callerSteamId, ulong targetSteamId);

    /// <summary>
    /// Prints a message, which may contain chat colors, to the player's chat.
    /// </summary>
    void PrintToChat(int slot, string message);

    /// <summary>
    /// The language the player has chosen with css_lang, or the server language for the server console (a null slot)
    /// and for players who have not chosen one. Messages are translated into it by
    /// <see cref="Localization.LocalizationExtensions"/>.
    /// </summary>
    CultureInfo GetLanguage(int? slot);

    /// <summary>
    /// Sets the language the player reads, as css_lang does, until they choose another one.
    /// </summary>
    void SetLanguage(ulong steamId, CultureInfo language);

    /// <summary>
    /// Returns the keys the player holds down, such as W or E, from the pawn they control: their own while alive, the
    /// observer pawn while dead or spectating. None if the player has no pawn yet.
    /// </summary>
    PlayerButtons GetButtons(int slot);

    /// <summary>
    /// Shows HTML in the center of the player's screen. It fades out unless shown again, so it is shown every tick
    /// for as long as it should stay.
    /// </summary>
    void PrintToCenterHtml(int slot, string html);

    /// <summary>
    /// Freezes the player in place while they are alive and walking, or lets them move again if they were frozen
    /// this way. Does nothing otherwise, e.g. while they are dead, on a ladder or in noclip.
    /// </summary>
    void SetMovementFrozen(int slot, bool frozen);

    /// <summary>
    /// Prints a message to the server console, without the chat colors it may contain.
    /// </summary>
    void PrintToServerConsole(string message);

    /// <summary>
    /// Runs a server console command. The command is run as is, so callers must not pass untrusted text unchecked.
    /// </summary>
    void ExecuteCommand(string command);

    /// <summary>
    /// Returns the round in progress, or null if the game rules are not available, e.g. before the first map load.
    /// </summary>
    RoundInfo? GetCurrentRound();

    IReadOnlyList<PluginInfo> GetLoadedPlugins();
}
