using System.Text.Json.Serialization;

namespace RconixAgent.Protocol.Models;

public sealed class RoundInfo
{
    [JsonPropertyName("number")]
    public int Number { get; set; }

    [JsonPropertyName("ct_score")]
    public int CtScore { get; set; }

    [JsonPropertyName("t_score")]
    public int TScore { get; set; }

    /// <summary>
    /// Creates the state of the round in progress; the game counts only completed rounds.
    /// </summary>
    public static RoundInfo FromRoundsPlayed(int totalRoundsPlayed, int ctScore, int tScore) => new()
    {
        Number = totalRoundsPlayed + 1,
        CtScore = ctScore,
        TScore = tScore
    };
}
