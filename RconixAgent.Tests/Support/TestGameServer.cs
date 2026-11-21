using System.Globalization;
using CounterStrikeSharp.API.Modules.Utils;
using NSubstitute;
using RconixAgent.Game;
using RconixAgent.Protocol.Models;

namespace RconixAgent.Tests.Support;

internal static class TestGameServer
{
    public const ulong SteamId = 76561198000000001;

    /// <summary>
    /// Returns a mocked game server with no players and no map loaded, whose work for the main game thread is posted
    /// to the given stand-in.
    /// </summary>
    public static IGameServer Create(GameThread gameThread)
    {
        IGameServer game = Substitute.For<IGameServer>();
        game.When(g => g.RunOnGameThread(Arg.Any<Action>())).Do(call => gameThread.Post(call.Arg<Action>()));
        game.MapName.Returns((string?)null);
        game.GetConVar(Arg.Any<string>()).Returns((string?)null);
        game.GetPlayers().Returns([]);
        game.GetLoadedPlugins().Returns([]);
        // Everyone, the server console included, reads English unless a test sets another language
        game.GetLanguage(Arg.Any<int?>()).Returns(CultureInfo.GetCultureInfo("en"));
        return game;
    }

    public static GamePlayer Player(int slot = 3, ulong steamId = SteamId) => new()
    {
        Slot = slot,
        Name = "PlayerOne",
        SteamId = steamId,
        AuthorizedSteamId = steamId,
        IpAddress = "198.51.100.7:27005",
        Ping = 25,
        Team = CsTeam.CounterTerrorist,
        Kills = 10,
        Assists = 2,
        Deaths = 3
    };

    public static GamePlayer Bot(int slot = 5) => new()
    {
        Slot = slot,
        Name = "Albert",
        IsBot = true,
        Team = CsTeam.Terrorist
    };

    public static void RaiseMapStarted(this IGameServer game, string mapName = "de_dust2") =>
        game.MapStarted += Raise.EventWith(new MapStartedEventArgs(mapName));

    public static PluginInfo Plugin() => new()
    {
        Name = "RconixAgent",
        Version = "1.0.0",
        Author = "rconix",
        Description = "Agent",
        Path = "/plugins/RconixAgent/RconixAgent.dll"
    };
}
