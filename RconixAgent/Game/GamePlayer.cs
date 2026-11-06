using CounterStrikeSharp.API.Modules.Utils;

namespace RconixAgent.Game;

/// <summary>
/// A player on the game server, as read when the player was looked up.
/// </summary>
public sealed record GamePlayer
{
    public required int Slot { get; init; }

    public required string Name { get; init; }

    /// <summary>
    /// SteamID64 as the client reported it; may not be authorized by Steam yet.
    /// </summary>
    public ulong SteamId { get; init; }

    /// <summary>
    /// SteamID64 authorized by Steam, or null until Steam has authorized the player.
    /// </summary>
    public ulong? AuthorizedSteamId { get; init; }

    public bool IsBot { get; init; }

    public string? IpAddress { get; init; }

    public uint Ping { get; init; }

    public CsTeam Team { get; init; }

    public int Kills { get; init; }

    public int Assists { get; init; }

    public int Deaths { get; init; }
}
