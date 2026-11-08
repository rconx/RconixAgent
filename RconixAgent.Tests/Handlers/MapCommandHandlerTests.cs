using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using RconixAgent.Game;
using RconixAgent.Handlers;
using RconixAgent.Protocol;
using RconixAgent.Tests.Support;

namespace RconixAgent.Tests.Handlers;

/// <summary>
/// Requests are validated off the game thread; the game thread only runs while a test runs a world update.
/// </summary>
public sealed class MapCommandHandlerTests : IDisposable
{
    private readonly GameThread _gameThread = new();
    private readonly IGameServer _game;
    private readonly TestConnection _connection = new();
    private readonly FakeLogger _logger = new();
    private readonly MapCommandHandler _handler;
    private bool _changedOffTheGameThread;

    public MapCommandHandlerTests()
    {
        _game = TestGameServer.Create(_gameThread);
        _game.When(game => game.ExecuteCommand(Arg.Any<string>())).Do(_ => RecordChange());
        _handler = new MapCommandHandler(_game, _logger);
    }

    [Theory]
    [InlineData("""{"map":"de_inferno"}""")]
    [InlineData("""{"map":"de_inferno","workshop_id":null}""")]
    public void MapIsChangedOnTheGameThread(string payload)
    {
        Handle(payload);
        _game.DidNotReceiveWithAnyArgs().ExecuteCommand(default!);
        _gameThread.RunWorldUpdate();

        _game.Received(1).ExecuteCommand("changelevel de_inferno");
        _game.ReceivedWithAnyArgs(1).ExecuteCommand(default!);
        Assert.False(_changedOffTheGameThread);
        _logger.AssertLogged(LogLevel.Information, "Changing the map to map de_inferno");
    }

    [Theory]
    [InlineData("""{"workshop_id":3625695743}""")]
    [InlineData("""{"map":null,"workshop_id":3625695743}""")]
    [InlineData("""{"map":"","workshop_id":3625695743}""")]
    public void WorkshopMapIsChangedOnTheGameThread(string payload)
    {
        Handle(payload);
        _game.DidNotReceiveWithAnyArgs().ExecuteCommand(default!);
        _gameThread.RunWorldUpdate();

        _game.Received(1).ExecuteCommand("host_workshop_map 3625695743");
        _game.ReceivedWithAnyArgs(1).ExecuteCommand(default!);
        Assert.False(_changedOffTheGameThread);
        _logger.AssertLogged(LogLevel.Information, "Changing the map to workshop item 3625695743");
    }

    [Fact]
    public void MapWinsOverWorkshopIdWithAWarning()
    {
        Handle("""{"map":"de_inferno","workshop_id":3625695743}""");
        _gameThread.RunWorldUpdate();

        _game.Received(1).ExecuteCommand("changelevel de_inferno");
        _game.ReceivedWithAnyArgs(1).ExecuteCommand(default!);
        _logger.AssertLogged(LogLevel.Warning,
            "CHANGE_MAP request has both map de_inferno and workshop ID 3625695743, changing to the map");
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"map":null,"workshop_id":null}""")]
    [InlineData("""{"map":"  "}""")]
    public void RequestWithoutAMapIsAnError(string payload)
    {
        Handle(payload);

        AssertNotChanged();
        _logger.AssertLogged(LogLevel.Error, "CHANGE_MAP request has neither a map nor a workshop ID");
    }

    [Fact]
    public void UnparsableRequestIsRefused()
    {
        Handle("not json");

        AssertNotChanged();
        _logger.AssertLogged(LogLevel.Warning, "Failed to parse CHANGE_MAP request");
    }

    [Theory]
    [InlineData("de_inferno; quit")]
    [InlineData("de_inferno quit")]
    [InlineData("de_\"inferno")]
    public void InvalidMapNameIsRefused(string map)
    {
        Handle($$"""{"map":{{System.Text.Json.JsonSerializer.Serialize(map)}}}""");

        AssertNotChanged();
        _logger.AssertLogged(LogLevel.Warning, "the map name is invalid");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void InvalidWorkshopIdIsRefused(long workshopId)
    {
        Handle($$"""{"workshop_id":{{workshopId}}}""");

        AssertNotChanged();
        _logger.AssertLogged(LogLevel.Warning, "the workshop ID is invalid");
    }

    [Fact]
    public void ChangeQueuedForALostConnectionIsDropped()
    {
        Handle("""{"map":"de_inferno"}""");
        _connection.Lose();
        _gameThread.RunWorldUpdate();

        _game.DidNotReceiveWithAnyArgs().ExecuteCommand(default!);
        _logger.AssertLogged(LogLevel.Warning, "Did not change the map to map de_inferno: the connection that requested it was lost");
    }

    [Fact]
    public void FailedChangeIsLogged()
    {
        InvalidOperationException failure = new("boom");
        _game.When(game => game.ExecuteCommand(Arg.Any<string>())).Throw(failure);

        Handle("""{"workshop_id":3625695743}""");
        _gameThread.RunWorldUpdate();

        Assert.Same(failure, Assert.Single(_logger.Collector.GetSnapshot(), record => record.Level == LogLevel.Error).Exception);
    }

    private void Handle(string payload) =>
        _handler.HandleChangeMap(_connection, new AgentMessage(-1, MessageType.ChangeMap, Encoding.UTF8.GetBytes(payload)));

    private void AssertNotChanged()
    {
        Assert.Equal(0, _gameThread.PendingCount);
        _game.DidNotReceiveWithAnyArgs().ExecuteCommand(default!);
    }

    private void RecordChange() => _changedOffTheGameThread |= !_gameThread.IsCurrent;

    public void Dispose() => _gameThread.Dispose();
}
