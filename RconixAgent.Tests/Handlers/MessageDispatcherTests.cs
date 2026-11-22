using System.Text;
using CounterStrikeSharp.API.Modules.Admin;
using CounterStrikeSharp.API.Modules.Entities;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using NSubstitute;
using RconixAgent.Config;
using RconixAgent.Game;
using RconixAgent.Handlers;
using RconixAgent.Protocol;
using RconixAgent.Services;
using RconixAgent.Tests.Support;

namespace RconixAgent.Tests.Handlers;

[Collection(AdminManagerCollection.Name)]
public sealed class MessageDispatcherTests : IDisposable
{
    private readonly GameThread _gameThread = new();
    private const ulong SteamId = 76561198000003001;
    private static readonly SteamID Player = new(SteamId);

    private readonly FakeLogger _logger = new();
    private readonly IGameServer _game;
    private readonly TestConnection _connection = new();
    private readonly PlayerRoleManager _roleManager;
    private readonly MessageDispatcher _dispatcher;

    public MessageDispatcherTests()
    {
        AgentConfig config = new();
        _game = TestGameServer.Create(_gameThread);
        _roleManager = new PlayerRoleManager(config);
        _dispatcher = new MessageDispatcher(new PlayerCommandHandler(_game, new AgentConfig(), _roleManager, new BannedPlayersCache(0), _logger),
            new RconCommandHandler(config, _game, _logger), new MapCommandHandler(_game, _logger), _logger);
    }

    [Fact]
    public void SetRconPasswordIsHandledByTheRconHandler()
    {
        _dispatcher.Dispatch(_connection, Message(MessageType.SetRconPassword, """{"password":"Xv8q-2LmT"}"""));
        _gameThread.RunWorldUpdate();

        _game.Received(1).SetConVar("rcon_password", "Xv8q-2LmT");
        Assert.Equal(MessageType.SetRconPassword, Assert.Single(_connection.Sent).Type);
    }

    [Fact]
    public void GrantRoleIsHandledByThePlayerHandler()
    {
        _roleManager.Grant(SteamId, "MODERATOR");

        _dispatcher.Dispatch(_connection, Message(MessageType.GrantRole, $$"""{"steam_id":{{SteamId}},"role":null}"""));
        _gameThread.RunWorldUpdate();

        Assert.Null(AdminManager.GetPlayerAdminData(Player));
    }

    [Fact]
    public void KickPlayerIsHandledByThePlayerHandler()
    {
        _dispatcher.Dispatch(_connection, Message(MessageType.KickPlayer, "{}"));

        _logger.AssertLogged(LogLevel.Warning, "Failed to parse KICK_PLAYER request");
    }

    [Fact]
    public void ChangeMapIsHandledByTheMapHandler()
    {
        _dispatcher.Dispatch(_connection, Message(MessageType.ChangeMap, """{"map":"de_inferno"}"""));
        _gameThread.RunWorldUpdate();

        _game.Received(1).ExecuteCommand("changelevel de_inferno");
    }

    [Theory]
    [InlineData(MessageType.Connect)]
    [InlineData(MessageType.Report)]
    [InlineData(MessageType.PlayerConnect)]
    [InlineData(MessageType.PlayerDisconnect)]
    [InlineData(MessageType.PlayerChat)]
    [InlineData(MessageType.RoundStart)]
    [InlineData((MessageType)5)] // Retired CONSOLE_LOG
    [InlineData((MessageType)6)] // Retired EXEC_COMMAND
    [InlineData((MessageType)7)] // Retired LIST_FILES
    [InlineData((MessageType)8)] // Retired READ_FILE
    [InlineData((MessageType)9)] // Retired READ_FILE_ERROR
    [InlineData((MessageType)10)] // Retired SEND_CONSOLE_LOGS
    [InlineData((MessageType)200)]
    public void MessagesWithoutAHandlerAreIgnored(MessageType type)
    {
        _dispatcher.Dispatch(_connection, new AgentMessage(-1, type, [0xFF]));

        Assert.Equal(0, _gameThread.PendingCount);
        _logger.AssertLogged(LogLevel.Warning, $"No handler registered for message type {type} ({(byte)type})");
        Assert.Empty(_connection.Sent);
        Assert.Empty(_game.ReceivedCalls());
    }

    private static AgentMessage Message(MessageType type, string payload) => new(-1, type, Encoding.UTF8.GetBytes(payload));

    public void Dispose()
    {
        _gameThread.Dispose();
        AdminManager.RemovePlayerAdminData(Player);
    }
}
