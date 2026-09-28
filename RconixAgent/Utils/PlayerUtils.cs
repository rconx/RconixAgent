using CounterStrikeSharp.API.Core;

namespace RconixAgent.Utils;

public static class PlayerUtils
{
    /// <summary>
    /// Resolves the player's SteamID64 as a string. Returns "BOT" for bots and "UNKNOWN" if it cannot be determined.
    /// </summary>
    public static string ResolveSteamId(CCSPlayerController? player)
    {
        if (player == null || !player.IsValid)
        {
            return "UNKNOWN";
        }

        if (player.IsBot)
        {
            return "BOT";
        }

        if (player.AuthorizedSteamID != null)
        {
            return player.AuthorizedSteamID.SteamId64.ToString();
        }

        return player.SteamID != 0 ? player.SteamID.ToString() : "UNKNOWN";
    }
}
