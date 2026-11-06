using CounterStrikeSharp.API.Modules.Utils;
using RconixAgent.Game;
using RconixAgent.Protocol.Models;

namespace RconixAgent.Utils;

public static class PlayerUtils
{
    /// <summary>
    /// Resolves the player's SteamID64 to report, preferring the one authorized by Steam. Returns 0 for bots.
    /// </summary>
    public static ulong ResolveSteamId(GamePlayer player)
    {
        if (player.IsBot)
        {
            return 0;
        }

        return player.AuthorizedSteamId ?? player.SteamId;
    }

    public static string ResolvePlayerTeam(GamePlayer player)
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
