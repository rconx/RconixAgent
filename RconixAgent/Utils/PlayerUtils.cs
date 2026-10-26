using System.Globalization;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Utils;
using RconixAgent.Protocol.Models;

namespace RconixAgent.Utils;

public static class PlayerUtils
{
    /// <summary>
    /// Resolves the player's SteamID64 as a string. Returns "BOT" for bots and "UNKNOWN" if it cannot be determined.
    /// </summary>
    public static string? ResolveSteamId(CCSPlayerController? player)
    {
        if (player == null || !player.IsValid)
        {
            return null;
        }

        if (player.IsBot)
        {
            return "BOT";
        }

        if (player.AuthorizedSteamID != null)
        {
            return player.AuthorizedSteamID.SteamId64.ToString(CultureInfo.InvariantCulture);
        }

        return player.SteamID != 0 ? player.SteamID.ToString(CultureInfo.InvariantCulture) : null;
    }

    /// <summary>
    /// Resolves the player's SteamID64 as a number. Returns 0 if it cannot be determined.
    /// </summary>
    public static ulong ResolveSteamId64(CCSPlayerController player)
    {
        return player.AuthorizedSteamID?.SteamId64 ?? player.SteamID;
    }

    public static PlayerTeam ResolvePlayerTeam(CCSPlayerController player)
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
