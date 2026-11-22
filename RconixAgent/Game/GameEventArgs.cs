namespace RconixAgent.Game;

/// <param name="timestamp">Stopwatch timestamp of when the engine raised the event.</param>
public sealed class TickEventArgs(long timestamp) : EventArgs
{
    public long Timestamp { get; } = timestamp;
}

public sealed class HibernationChangedEventArgs(bool isHibernating) : EventArgs
{
    public bool IsHibernating { get; } = isHibernating;
}

public sealed class MapStartedEventArgs(string mapName) : EventArgs
{
    public string MapName { get; } = mapName;
}

public sealed class PlayerConnectedEventArgs(GamePlayer player) : EventArgs
{
    public GamePlayer Player { get; } = player;
}

/// <param name="slot">The slot of the authorized player.</param>
/// <param name="steamId">The SteamID64 that Steam has authorized for the player.</param>
public sealed class PlayerAuthorizedEventArgs(int slot, ulong steamId) : EventArgs
{
    public int Slot { get; } = slot;
    public ulong SteamId { get; } = steamId;
}

/// <param name="player">The disconnecting player, or null if the player is no longer known.</param>
/// <param name="userId">User ID of the disconnecting player.</param>
/// <param name="reason">Network disconnection reason code.</param>
public sealed class PlayerDisconnectedEventArgs(GamePlayer? player, int userId, int reason) : EventArgs
{
    public GamePlayer? Player { get; } = player;
    public int UserId { get; } = userId;
    public int Reason { get; } = reason;
}

/// <param name="player">The chatting player, or null if the player is not known.</param>
public sealed class PlayerChatEventArgs(GamePlayer? player, string message, bool isTeamOnly) : EventArgs
{
    public GamePlayer? Player { get; } = player;
    public string Message { get; } = message;
    public bool IsTeamOnly { get; } = isTeamOnly;
}

/// <param name="reason">The reason the engine gives for the shutdown, such as "restart" or "quit".</param>
public sealed class ServerShuttingDownEventArgs(string? reason) : EventArgs
{
    public string? Reason { get; } = reason;
}
