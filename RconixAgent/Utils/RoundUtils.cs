using System.Linq;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Utils;
using RconixAgent.Protocol.Models;

namespace RconixAgent.Utils;

public static class RoundUtils
{
    /// <summary>
    /// Reads the current round number and team scores. Must be called on the main game thread.
    /// Returns null if the game rules are not available, e.g. before the first map load.
    /// </summary>
    public static RoundInfo? GetCurrentRound()
    {
        try
        {
            CCSGameRules? gameRules = Utilities
                .FindAllEntitiesByDesignerName<CCSGameRulesProxy>("cs_gamerules")
                .FirstOrDefault()?
                .GameRules;
            if (gameRules == null)
            {
                return null;
            }

            int ctScore = 0;
            int tScore = 0;
            foreach (CCSTeam team in Utilities.FindAllEntitiesByDesignerName<CCSTeam>("cs_team_manager"))
            {
                if (team.TeamNum == (byte)CsTeam.CounterTerrorist)
                {
                    ctScore = team.Score;
                }
                else if (team.TeamNum == (byte)CsTeam.Terrorist)
                {
                    tScore = team.Score;
                }
            }

            return RoundInfo.FromRoundsPlayed(gameRules.TotalRoundsPlayed, ctScore, tScore);
        }
        catch
        {
            return null;
        }
    }
}
