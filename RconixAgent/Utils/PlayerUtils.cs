using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Utils;
using RconixAgent.Protocol.Models;

namespace RconixAgent.Utils;

public static class PlayerUtils
{
    /// <summary>
    /// Resolves the player's SteamID64. Returns 0 for bots and if it cannot be determined.
    /// </summary>
    public static ulong ResolveSteamId(CCSPlayerController player)
    {
        if (player.IsBot)
        {
            return 0;
        }

        return player.AuthorizedSteamID?.SteamId64 ?? player.SteamID;
    }

    public static string ResolvePlayerTeam(CCSPlayerController player)
    {
        return player.Team switch
        {
            CsTeam.CounterTerrorist => PlayerTeam.CT,
            CsTeam.Terrorist => PlayerTeam.T,
            CsTeam.Spectator => PlayerTeam.SPECTATOR,
            _ => PlayerTeam.NONE
        };
    }
}
