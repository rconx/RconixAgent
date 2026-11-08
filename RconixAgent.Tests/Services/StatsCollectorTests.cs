using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using RconixAgent.Config;
using RconixAgent.Game;
using RconixAgent.Protocol.Models;
using RconixAgent.Services;
using RconixAgent.Tests.Support;

namespace RconixAgent.Tests.Services;

public sealed class StatsCollectorTests : IDisposable
{
    private readonly GameThread _gameThread = new();
    private readonly IGameServer _game;
    private readonly FakeLogger _logger = new();
    private readonly string _gameDirectory = Directory.CreateTempSubdirectory("RconixAgent.Tests.").FullName;

    public StatsCollectorTests()
    {
        _game = TestGameServer.Create(_gameThread);
        _game.GameDirectory.Returns(_gameDirectory);
    }

    [Fact]
    public async Task ConnectPayloadWaitsForTheFirstMapLoad()
    {
        StatsCollector collector = CreateCollector();

        Task<ConnectPayload> pending = collector.GetConnectPayload();
        _gameThread.RunWorldUpdate();
        Assert.Equal(0, _gameThread.PendingCount);
        Assert.False(pending.IsCompleted);

        _game.RaiseMapStarted();

        Assert.Equal("token", (await _gameThread.RunUntilAsync(pending)).AuthToken);
    }

    [Fact]
    public async Task MapLoadedBeforeTheCollectorWasCreatedIsNotWaitedFor()
    {
        _game.MapName.Returns("de_dust2");

        ConnectPayload payload = await _gameThread.RunUntilAsync(CreateCollector().GetConnectPayload());

        Assert.Equal("de_dust2", payload.Map);
    }

    [Fact]
    public async Task ConnectPayloadDescribesTheGameServer()
    {
        File.WriteAllText(SteamInf(), "ServerVersion=2000282\nPatchVersion=1.40.4.1\n");
        _game.CounterStrikeSharpVersion.Returns("1.0.360");
        _game.MapName.Returns("de_mirage");
        _game.MaxPlayers.Returns(32);
        _game.GetConVar("hostname").Returns("  Rconix #1  ");
        _game.GetConVar("metamod_version").Returns(" 2.0.0-dev+1313\n");
        _game.GetConVar("net_public_adr").Returns("203.0.113.5");
        _game.GetIntConVar("hostport").Returns(27015);
        _game.GetConVar("rcon_password").Returns("Xv8q-2LmT");
        _game.GetCurrentRound().Returns(RoundInfo.FromRoundsPlayed(4, 3, 1));
        _game.GetLoadedPlugins().Returns([TestGameServer.Plugin()]);
        StatsCollector collector = CreateCollector();

        ConnectPayload payload = await _gameThread.RunUntilAsync(collector.GetConnectPayload());

        Assert.Equal("token", payload.AuthToken);
        Assert.Equal("1.2.3", payload.AgentVersion);
        Assert.Equal("1.40.4.1", payload.CounterStrikeVersion);
        Assert.Equal("1.0.360", payload.CounterStrikeSharpVersion);
        Assert.Equal("2.0.0-dev+1313", payload.MetamodVersion);
        Assert.Equal(32, payload.MaxPlayersLimit);
        Assert.Equal("de_mirage", payload.Map);
        Assert.Equal("Rconix #1", payload.Hostname);
        Assert.Equal("203.0.113.5", payload.ServerIp);
        Assert.Equal(27015, payload.Port);
        Assert.True(payload.RconManagementEnabled);
        Assert.Equal("Xv8q-2LmT", payload.RconPassword);
        Assert.Equal(5, payload.Round?.Number);
        Assert.Equal("RconixAgent", Assert.Single(payload.Plugins).Name);
        Assert.InRange(payload.CpuUsage, 0, 100);
        Assert.True(payload.MemoryInfo.WorkingSetBytes > 0);
    }

    [Fact]
    public async Task PlayersAreReportedWithTheirConnectionTime()
    {
        GamePlayer bot = TestGameServer.Bot(slot: 5) with { SteamId = 90071992547409920, Ping = 5 };
        _game.GetPlayers().Returns([TestGameServer.Player(slot: 3), bot]);
        StatsCollector collector = CreateCollector();
        collector.RecordPlayerConnected(3, 1792300000000);
        collector.RecordPlayerConnected(4, 1792300005000);

        IReadOnlyList<PlayerInfo> players = (await _gameThread.RunUntilAsync(collector.GetReportPayload())).Players;

        Assert.Equal(2, players.Count);
        PlayerInfo player = players[0];
        Assert.Equal(3, player.Slot);
        Assert.Equal("PlayerOne", player.Nickname);
        Assert.Equal(TestGameServer.SteamId, player.SteamId);
        Assert.False(player.IsBot);
        Assert.Equal(25U, player.Ping);
        Assert.Equal(1792300000000, player.ConnectedAt);
        Assert.Equal((10, 2, 3), (player.Kills, player.Assists, player.Deaths));
        Assert.Equal(PlayerTeam.CT, player.Team);
        Assert.Equal("198.51.100.7:27005", player.IpAddress);

        PlayerInfo reportedBot = players[1];
        Assert.Equal(0UL, reportedBot.SteamId);
        Assert.True(reportedBot.IsBot);
        Assert.Equal(0, reportedBot.ConnectedAt);
        Assert.Equal(PlayerTeam.T, reportedBot.Team);
    }

    [Fact]
    public async Task DisconnectedPlayerIsNoLongerReportedWithItsConnectionTime()
    {
        _game.GetPlayers().Returns([TestGameServer.Player(slot: 3)]);
        StatsCollector collector = CreateCollector();
        collector.RecordPlayerConnected(3, 1792300000000);

        collector.RecordPlayerDisconnected(3);

        ReportPayload report = await _gameThread.RunUntilAsync(collector.GetReportPayload());
        Assert.Equal(0, Assert.Single(report.Players).ConnectedAt);
    }

    [Theory]
    [InlineData("203.0.113.5", "10.0.0.1", "203.0.113.5")]
    [InlineData("0.0.0.0", "10.0.0.1", "10.0.0.1")]
    [InlineData("  ", "10.0.0.1", "10.0.0.1")]
    [InlineData(null, "10.0.0.1", "10.0.0.1")]
    [InlineData("0.0.0.0", "0.0.0.0", null)]
    [InlineData(null, null, null)]
    public async Task ServerIpIsThePublicAddressOrElseTheBoundAddress(string? publicAddress, string? boundAddress, string? serverIp)
    {
        _game.GetConVar("net_public_adr").Returns(publicAddress);
        _game.GetConVar("ip").Returns(boundAddress);

        Assert.Equal(serverIp, (await GetConnectPayload()).ServerIp);
    }

    [Theory]
    [InlineData(27015, 27015)]
    [InlineData(0, null)]
    [InlineData(-1, null)]
    [InlineData(null, null)]
    public async Task ServerPortIsReportedOnlyWhenPositive(int? hostPort, int? port)
    {
        _game.GetIntConVar("hostport").Returns(hostPort);

        Assert.Equal(port, (await GetConnectPayload()).Port);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public async Task BlankHostnameAndMetamodVersionAreNotReported(string? value)
    {
        _game.GetConVar("hostname").Returns(value);
        _game.GetConVar("metamod_version").Returns(value);

        ConnectPayload payload = await GetConnectPayload();

        Assert.Null(payload.Hostname);
        Assert.Null(payload.MetamodVersion);
    }

    [Fact]
    public async Task GameStateThatCannotBeReadIsLeftOutInsteadOfFailingThePayload()
    {
        InvalidOperationException failure = new("Not available");
        _game.MapName.Throws(failure);
        _game.MaxPlayers.Throws(failure);
        _game.GetConVar(Arg.Any<string>()).Throws(failure);
        _game.GetIntConVar(Arg.Any<string>()).Throws(failure);
        _game.GetPlayers().Throws(failure);
        _game.GetLoadedPlugins().Throws(failure);
        StatsCollector collector = CreateCollector();
        _game.RaiseMapStarted();

        ConnectPayload payload = await _gameThread.RunUntilAsync(collector.GetConnectPayload());

        Assert.Null(payload.Map);
        Assert.Equal(0, payload.MaxPlayersLimit);
        Assert.Null(payload.Hostname);
        Assert.Null(payload.ServerIp);
        Assert.Null(payload.Port);
        Assert.Null(payload.MetamodVersion);
        Assert.Null(payload.RconPassword);
        Assert.Empty(payload.Players);
        Assert.Empty(payload.Plugins);
        _logger.AssertLogged(LogLevel.Warning, "Failed to read metamod_version convar");
        _logger.AssertLogged(LogLevel.Warning, "Failed to read rcon_password");
        _logger.AssertLogged(LogLevel.Error, "Error while gathering player list");
        _logger.AssertLogged(LogLevel.Warning, "Failed to query loaded plugins");
    }

    [Fact]
    public async Task ReportIsGatheredOnTheGameThread()
    {
        bool readOnGameThread = false;
        _game.GetPlayers().Returns(_ =>
        {
            readOnGameThread = _gameThread.IsCurrent;
            return [TestGameServer.Player()];
        });
        _game.MapName.Returns("de_dust2");
        _game.MaxPlayers.Returns(10);
        _game.GetCurrentRound().Returns(RoundInfo.FromRoundsPlayed(12, 7, 5));
        _game.GetConVar("rcon_password").Returns("Xv8q-2LmT");
        _game.GetConVar("hostname").Returns("  Rconix #1  ");
        _game.GetConVar("net_public_adr").Returns("203.0.113.5");
        StatsCollector collector = CreateCollector();

        Task<ReportPayload> pending = collector.GetReportPayload();
        Assert.False(pending.IsCompleted);
        ReportPayload report = await _gameThread.RunUntilAsync(pending);

        Assert.True(readOnGameThread);
        Assert.Equal("de_dust2", report.Map);
        Assert.Equal("Rconix #1", report.Hostname);
        Assert.Equal("203.0.113.5", report.ServerIp);
        Assert.Equal(10, report.MaxPlayersLimit);
        Assert.Equal(13, report.Round?.Number);
        Assert.Equal("Xv8q-2LmT", report.RconPassword);
        Assert.Single(report.Players);
        Assert.Null(report.TickStats);
        Assert.InRange(report.CpuUsage, 0, 100);
        Assert.True(report.MemoryInfo.WorkingSetBytes > 0);
        Assert.True(report.WorkingSetMaxBytes >= report.MemoryInfo.WorkingSetBytes);
    }

    [Fact]
    public async Task WorkshopMapsAreReportedOnConnectAndInReports()
    {
        string item = Path.Combine(_gameDirectory, "bin", "linuxsteamrt64", "steamapps", "workshop", "content", "730", "3070346180");
        Directory.CreateDirectory(item);
        TestVpk.WriteMaps(Path.Combine(item, "3070346180.vpk"), "mp_raid");
        File.WriteAllText(Path.Combine(item, "publish_data.txt"), "\"publish_data\"\n{\n\t\"title\"\t\t\"Raid - Black Ops II\"\n\t\"source_folder\"\t\t\"mp_raid\"\n}\n");
        _game.MapName.Returns("de_dust2");
        StatsCollector collector = CreateCollector();

        ConnectPayload connect = await _gameThread.RunUntilAsync(collector.GetConnectPayload());
        ReportPayload report = await _gameThread.RunUntilAsync(collector.GetReportPayload());

        WorkshopMapInfo connectMap = Assert.Single(connect.WorkshopMaps);
        Assert.Equal((3070346180UL, "Raid - Black Ops II"), (connectMap.WorkshopId, connectMap.Title));
        Assert.Equal(["mp_raid"], connectMap.Maps);
        WorkshopMapInfo reportMap = Assert.Single(report.WorkshopMaps);
        Assert.Equal((3070346180UL, "Raid - Black Ops II"), (reportMap.WorkshopId, reportMap.Title));
        Assert.Equal(["mp_raid"], reportMap.Maps);
    }

    [Fact]
    public async Task NoWorkshopMapsAreReportedWithoutTheWorkshopDirectory()
    {
        Assert.Empty((await GetConnectPayload()).WorkshopMaps);
    }

    [Fact]
    public async Task ReportTellsTheHibernationStateAtTheTimeOfCollection()
    {
        StatsCollector collector = CreateCollector();
        Assert.Null((await _gameThread.RunUntilAsync(collector.GetReportPayload())).IsHibernating);

        RaiseHibernation(true);
        Task<ReportPayload> pending = collector.GetReportPayload();
        _gameThread.RunWorldUpdate();
        RaiseHibernation(false);

        Assert.True((await pending).IsHibernating);
        Assert.False((await _gameThread.RunUntilAsync(collector.GetReportPayload())).IsHibernating);
    }

    [Fact]
    public async Task ReportCarriesTheTicksMeasuredSinceTheSessionStarted()
    {
        StatsCollector collector = CreateCollector();
        RecordTick(0);
        collector.Reset();
        RecordTick(15625);
        RecordTick(31250);

        TickStatsInfo? ticks = (await _gameThread.RunUntilAsync(collector.GetReportPayload())).TickStats;
        Assert.Equal(2, ticks?.Count);

        RecordTick(46875);
        collector.StopCollection();
        Assert.Null((await _gameThread.RunUntilAsync(collector.GetReportPayload())).TickStats);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RconPasswordIsSentOnlyWhileRconManagementIsEnabled(bool enabled)
    {
        _game.GetConVar("rcon_password").Returns("Xv8q-2LmT");
        _game.MapName.Returns("de_dust2");
        StatsCollector collector = CreateCollector(new AgentConfig { AuthToken = "token", RconServerManagementEnabled = enabled });

        ConnectPayload connect = await _gameThread.RunUntilAsync(collector.GetConnectPayload());
        ReportPayload report = await _gameThread.RunUntilAsync(collector.GetReportPayload());

        Assert.Equal(enabled, connect.RconManagementEnabled);
        Assert.Equal(enabled ? "Xv8q-2LmT" : null, connect.RconPassword);
        Assert.Equal(enabled ? "Xv8q-2LmT" : null, report.RconPassword);
        _game.Received(enabled ? 2 : 0).GetConVar("rcon_password");
    }

    [Fact]
    public async Task MissingRconPasswordIsSentAsEmpty()
    {
        ReportPayload report = await _gameThread.RunUntilAsync(CreateCollector().GetReportPayload());

        Assert.Equal("", report.RconPassword);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CancelledCollectionDoesNotReadTheGameState(bool connect)
    {
        _game.MapName.Returns("de_dust2");
        StatsCollector collector = CreateCollector();
        using CancellationTokenSource cancellation = new();
        Task pending = connect ? collector.GetConnectPayload(cancellation.Token) : collector.GetReportPayload(cancellation.Token);
        await TestExtensions.WaitUntilAsync(() => _gameThread.PendingCount == 1);

        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        _gameThread.RunWorldUpdate();

        _game.DidNotReceive().GetPlayers();
    }

    [Fact]
    public async Task ConnectPayloadCancelledBeforeTheFirstMapLoadIsNeverGathered()
    {
        StatsCollector collector = CreateCollector();
        using CancellationTokenSource cancellation = new();
        Task pending = collector.GetConnectPayload(cancellation.Token);

        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        _game.RaiseMapStarted();

        Assert.Equal(0, _gameThread.PendingCount);
    }

    [Theory]
    [InlineData("ClientVersion=2000282\nServerVersion=2000282\nPatchVersion=1.40.4.1\nProductName=cs2\n", "1.40.4.1")]
    [InlineData("PatchVersion=1.40.4.1\nServerVersion=2000282\n", "1.40.4.1")]
    [InlineData("ServerVersion=2000282\nProductName=cs2\n", "2000282")]
    [InlineData("PatchVersion=\nServerVersion=2000282\n", "2000282")]
    [InlineData("  patchversion =  1.40.4.1  \r\nappID=730\r\n", "1.40.4.1")]
    [InlineData("PatchVersion=1.40.4.1=beta\n", "1.40.4.1=beta")]
    [InlineData("ProductName=cs2\nappID=730\n", null)]
    [InlineData("", null)]
    public async Task CounterStrikeVersionIsThePatchVersionOrElseTheServerVersionFromSteamInf(string steamInf, string? version)
    {
        File.WriteAllText(SteamInf(), steamInf);

        Assert.Equal(version, (await GetConnectPayload()).CounterStrikeVersion);
    }

    [Fact]
    public async Task CounterStrikeVersionIsUnknownWithoutSteamInf()
    {
        Assert.Null((await GetConnectPayload()).CounterStrikeVersion);
        _logger.AssertLogged(LogLevel.Warning, "Failed to read steam.inf");
    }

    [Fact]
    public void UnknownGameDirectoryFallsBackToTheApplicationDirectory()
    {
        _game.GameDirectory.Returns("");

        CreateCollector();

        _logger.AssertLogged(LogLevel.Warning, $"Game directory is unavailable, falling back to {AppDomain.CurrentDomain.BaseDirectory}");
    }

    [Fact]
    public void GameDirectoryThatCannotBeReadFallsBackToTheApplicationDirectory()
    {
        _game.GameDirectory.Throws(new InvalidOperationException("Not available"));

        CreateCollector();

        _logger.AssertLogged(LogLevel.Warning, "Failed to resolve game directory");
        _logger.AssertLogged(LogLevel.Warning, "Game directory is unavailable");
    }

    private StatsCollector CreateCollector(AgentConfig? config = null) =>
        new(_game, config ?? new AgentConfig { AuthToken = "token" }, "1.2.3", _logger);

    private Task<ConnectPayload> GetConnectPayload()
    {
        _game.MapName.Returns("de_dust2");
        return _gameThread.RunUntilAsync(CreateCollector().GetConnectPayload());
    }

    private void RaiseHibernation(bool isHibernating) =>
        _game.HibernationChanged += Raise.EventWith(new HibernationChangedEventArgs(isHibernating));

    private void RecordTick(double startUs)
    {
        long start = (long)(startUs * Stopwatch.Frequency / 1_000_000);
        _game.Tick += Raise.EventWith(new TickEventArgs(start));
        _game.EntityThinkStarted += Raise.EventWith(new TickEventArgs(start));
        _game.EntityThinkEnded += Raise.EventWith(new TickEventArgs(start + (Stopwatch.Frequency / 1000)));
    }

    private string SteamInf()
    {
        string directory = Path.Combine(_gameDirectory, "csgo");
        Directory.CreateDirectory(directory);
        return Path.Combine(directory, "steam.inf");
    }

    public void Dispose()
    {
        _gameThread.Dispose();
        Directory.Delete(_gameDirectory, recursive: true);
    }
}
