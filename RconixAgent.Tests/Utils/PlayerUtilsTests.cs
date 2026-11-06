using CounterStrikeSharp.API.Modules.Utils;
using RconixAgent.Game;
using RconixAgent.Protocol.Models;
using RconixAgent.Tests.Support;
using RconixAgent.Utils;

namespace RconixAgent.Tests.Utils;

public sealed class PlayerUtilsTests
{
    [Fact]
    public void SteamIdAuthorizedBySteamIsPreferred()
    {
        GamePlayer player = TestGameServer.Player() with { SteamId = 76561198000000002, AuthorizedSteamId = 76561198000000001 };

        Assert.Equal(76561198000000001UL, PlayerUtils.ResolveSteamId(player));
    }

    [Fact]
    public void ReportedSteamIdIsUsedUntilSteamHasAuthorizedThePlayer()
    {
        GamePlayer player = TestGameServer.Player() with { SteamId = 76561198000000002, AuthorizedSteamId = null };

        Assert.Equal(76561198000000002UL, PlayerUtils.ResolveSteamId(player));
    }

    [Fact]
    public void BotsHaveNoSteamId()
    {
        GamePlayer bot = TestGameServer.Bot() with { SteamId = 90071992547409920, AuthorizedSteamId = 90071992547409920 };

        Assert.Equal(0UL, PlayerUtils.ResolveSteamId(bot));
    }

    [Theory]
    [InlineData(CsTeam.CounterTerrorist, PlayerTeam.CT)]
    [InlineData(CsTeam.Terrorist, PlayerTeam.T)]
    [InlineData(CsTeam.Spectator, PlayerTeam.SPECTATOR)]
    [InlineData(CsTeam.None, PlayerTeam.NONE)]
    [InlineData((CsTeam)42, PlayerTeam.NONE)]
    public void TeamIsReportedByItsProtocolName(CsTeam team, string playerTeam)
    {
        Assert.Equal(playerTeam, PlayerUtils.ResolvePlayerTeam(TestGameServer.Player() with { Team = team }));
    }
}
