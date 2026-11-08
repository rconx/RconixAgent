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

    event EventHandler<PlayerDisconnectedEventArgs>? PlayerDisconnected;

    event EventHandler<PlayerChatEventArgs>? PlayerChatted;

    event EventHandler? RoundStarted;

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
