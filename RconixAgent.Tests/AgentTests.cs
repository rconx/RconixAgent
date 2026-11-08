using System.Text;
using CounterStrikeSharp.API.Modules.Admin;
using CounterStrikeSharp.API.Modules.Entities;
using CounterStrikeSharp.API.ValveConstants.Protobuf;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using NSubstitute;
using RconixAgent.Config;
using RconixAgent.Game;
using RconixAgent.Protocol;
using RconixAgent.Protocol.Models;
using RconixAgent.Tests.Support;

namespace RconixAgent.Tests;

/// <summary>
/// The whole agent against a mocked game server and a local agent server; the game thread runs only while a test
/// waits for the agent, as world updates would.
/// </summary>
[Collection(AdminManagerCollection.Name)]
public sealed class AgentTests : IDisposable
{
    private const ulong SteamId = 76561198000005001;
    private static readonly SteamID Player = new(SteamId);

    private readonly AgentServer _server = new();
    private readonly GameThread _gameThread = new();
    private readonly IGameServer _game;
    private readonly FakeLogger _logger = new();
    private readonly AgentConfig _config;
    private readonly Agent _agent;

    public AgentTests()
    {
        _game = TestGameServer.Create(_gameThread);
        _game.MapName.Returns("de_mirage");
        _game.FindPlayer(SteamId).Returns(TestGameServer.Player(slot: 4, steamId: SteamId));
        _config = new AgentConfig { AuthToken = "token", ServerUrl = _server.Url, ReportIntervalSeconds = 0 };
        _agent = new Agent(_game, _config, "1.2.3", _logger);
    }

    [Theory]
    [InlineData(AgentConfig.PlaceholderAuthToken)]
    [InlineData("")]
    public async Task AgentWithoutAnAuthTokenDoesNotConnect(string authToken)
    {
        _config.AuthToken = authToken;

        _agent.Start();

        await _server.AssertNoConnectionAsync(TimeSpan.FromSeconds(1));
        _logger.AssertLogged(LogLevel.Error, "RconixAgent is not connected: no auth token configured.");
    }

    [Fact]
    public async Task AgentRegistersWithTheStateOfTheGameServer()
    {
        _game.GetConVar("hostname").Returns("Rconix #1");
        _game.GetPlayers().Returns([TestGameServer.Player(slot: 4, steamId: SteamId)]);
        _agent.Start();

        using ServerConnection connection = await _server.AcceptAsync();
        AgentMessage connect = await _gameThread.RunUntilAsync(connection.ReceiveAsync(MessageType.Connect));

        ConnectPayload? payload = connect.GetPayloadAsJson<ConnectPayload>();
        Assert.NotNull(payload);
        Assert.Equal("token", payload.AuthToken);
        Assert.Equal("1.2.3", payload.AgentVersion);
        Assert.Equal("de_mirage", payload.Map);
        Assert.Equal("Rconix #1", payload.Hostname);
        Assert.Equal(SteamId, Assert.Single(payload.Players).SteamId);
        _logger.AssertLogged(LogLevel.Information, $"RconixAgent successfully loaded. Target Server URL: {_server.Url}");
    }

    [Fact]
    public async Task ServerCommandsAreHandledOnTheGameThread()
    {
        bool kickedOnGameThread = false;
        _game.When(game => game.KickPlayer(4, NetworkDisconnectionReason.NETWORK_DISCONNECT_KICKBANADDED))
            .Do(_ => kickedOnGameThread = _gameThread.IsCurrent);
        using ServerConnection connection = await StartRegisteredAsync();

        await connection.SendAsync(Message(MessageType.KickPlayer, $$"""{"steam_id":{{SteamId}},"reason":"BANNED"}"""));

        await _gameThread.RunUntilAsync(() => kickedOnGameThread);
    }

    [Fact]
    public async Task RconPasswordChangeIsAnswered()
    {
        using ServerConnection connection = await StartRegisteredAsync();

        await connection.SendAsync(Message(MessageType.SetRconPassword, """{"password":"Xv8q-2LmT"}""", messageId: -12));

        AgentMessage response = await _gameThread.RunUntilAsync(connection.ReceiveAsync(MessageType.SetRconPassword));
        Assert.Equal(-12, response.MessageId);
        Assert.Equal("""{"success":true}""", response.GetPayloadAsString());
        _game.Received(1).SetConVar("rcon_password", "Xv8q-2LmT");
    }

    [Fact]
    public async Task InvalidRequestIsRefusedWithoutTheGameThread()
    {
        using ServerConnection connection = await StartRegisteredAsync();

        await connection.SendAsync(Message(MessageType.SetRconPassword, """{"password":"with space"}""", messageId: -13));

        AgentMessage response = await connection.ReceiveAsync(MessageType.SetRconPassword);
        Assert.Equal(-13, response.MessageId);
        Assert.Contains("\"success\":false", response.GetPayloadAsString(), StringComparison.Ordinal);
        Assert.Equal(0, _gameThread.PendingCount);
        _game.DidNotReceiveWithAnyArgs().SetConVar(default!, default!);
    }

    [Fact]
    public async Task GameEventsAreReportedToTheServer()
    {
        GamePlayer player = TestGameServer.Player(slot: 4, steamId: SteamId);
        _game.GetCurrentRound().Returns(RoundInfo.FromRoundsPlayed(0, 0, 0));
        using ServerConnection connection = await StartRegisteredAsync();

        _game.PlayerConnected += Raise.EventWith(new PlayerConnectedEventArgs(player));
        _game.RoundStarted += Raise.Event();
        _game.PlayerChatted += Raise.EventWith(new PlayerChatEventArgs(player, "gg", false));
        _game.PlayerDisconnected += Raise.EventWith(new PlayerDisconnectedEventArgs(player, 4, 2));

        await connection.ReceiveAsync(MessageType.PlayerConnect);
        await connection.ReceiveAsync(MessageType.RoundStart);
        await connection.ReceiveAsync(MessageType.PlayerChat);
        await connection.ReceiveAsync(MessageType.PlayerDisconnect);
    }

    [Fact]
    public async Task GrantedRolesAreRevokedWhenTheConnectionIsLost()
    {
        using ServerConnection connection = await StartRegisteredAsync();
        await GrantModeratorAsync(connection);

        connection.Abort();

        await _gameThread.RunUntilAsync(() => AdminManager.GetPlayerAdminData(Player) == null);
    }

    [Fact]
    public async Task StoppingTheAgentRevokesGrantedRolesAndDisconnects()
    {
        using ServerConnection connection = await StartRegisteredAsync();
        await GrantModeratorAsync(connection);

        _agent.Dispose();

        Assert.Null(AdminManager.GetPlayerAdminData(Player));
        await connection.Closed;
        await _server.AssertNoConnectionAsync(TimeSpan.FromSeconds(1.5));
        _logger.AssertLogged(LogLevel.Information, "RconixAgent unloaded.");
    }

    [Theory]
    [InlineData("restart", DisconnectReason.Restart)]
    [InlineData("quit", DisconnectReason.Shutdown)]
    [InlineData(null, DisconnectReason.Shutdown)]
    public async Task ServerShutdownIsReportedBeforeTheConnectionIsLost(string? engineReason, string reason)
    {
        using ServerConnection connection = await StartRegisteredAsync();

        _game.ShuttingDown += Raise.EventWith(new ServerShuttingDownEventArgs(engineReason));

        AgentMessage disconnect = await connection.ReceiveAsync(MessageType.Disconnect);
        Assert.Equal(reason, disconnect.GetPayloadAsJson<DisconnectPayload>()?.Reason);
    }

    [Fact]
    public async Task OnlyTheFirstDisconnectReasonIsReported()
    {
        using ServerConnection connection = await StartRegisteredAsync();

        _game.FatalShutdownStarted += Raise.Event();
        _agent.ReportDisconnect(DisconnectReason.PluginUnloaded);

        AgentMessage disconnect = await connection.ReceiveAsync(MessageType.Disconnect);
        Assert.Equal(DisconnectReason.Crash, disconnect.GetPayloadAsJson<DisconnectPayload>()?.Reason);
        await connection.AssertNoMessageAsync(TimeSpan.FromMilliseconds(500));
    }

    [Fact]
    public void AgentThatNeverStartedCanBeStopped()
    {
        _agent.Dispose();

        _logger.AssertLogged(LogLevel.Information, "RconixAgent unloaded.");
    }

    private async Task<ServerConnection> StartRegisteredAsync()
    {
        _agent.Start();
        ServerConnection connection = await _server.AcceptAsync();
        AgentMessage connect = await _gameThread.RunUntilAsync(connection.ReceiveAsync(MessageType.Connect));
        await connection.RespondAsync(connect, new ConnectResponse { Success = true });

        // Messages are dropped until the agent has handled the CONNECT response. A request it refuses at once is
        // handled after that response and answered only once registered, so its answer shows the agent is registered.
        await connection.SendAsync(Message(MessageType.SetRconPassword, "{}", messageId: short.MinValue));
        Assert.Equal(short.MinValue, (await connection.ReceiveAsync(MessageType.SetRconPassword)).MessageId);
        return connection;
    }

    private async Task GrantModeratorAsync(ServerConnection connection)
    {
        await connection.SendAsync(Message(MessageType.GrantRole, $$"""{"steam_id":{{SteamId}},"role":"MODERATOR"}"""));
        await _gameThread.RunUntilAsync(() => AdminManager.GetPlayerAdminData(Player) != null);
        Assert.Equal(50U, AdminManager.GetPlayerImmunity(Player));
    }

    private static AgentMessage Message(MessageType type, string payload, short messageId = -1) =>
        new(messageId, type, Encoding.UTF8.GetBytes(payload));

    public void Dispose()
    {
        _agent.Dispose();
        _server.Dispose();
        _gameThread.Dispose();
        AdminManager.RemovePlayerAdminData(Player);
    }
}
