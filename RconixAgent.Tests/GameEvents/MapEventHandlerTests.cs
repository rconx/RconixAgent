using NSubstitute;
using RconixAgent.Game;
using RconixAgent.Protocol;
using RconixAgent.Tests.Support;

namespace RconixAgent.Tests.GameEvents;

public sealed class MapEventHandlerTests : IAsyncLifetime
{
    private readonly IGameServer _game = Substitute.For<IGameServer>();
    private RegisteredClient _agent = null!;

    public async Task InitializeAsync()
    {
        _agent = await RegisteredClient.StartAsync();
        new MapEventHandler(_game, _agent.Client).Register();
    }

    [Fact]
    public async Task LoadedMapIsReported()
    {
        _game.RaiseMapStarted("de_ancient");

        AgentMessage message = await _agent.Connection.ReceiveAsync(MessageType.MapChange);
        Assert.Equal("""{"map":"de_ancient"}""", message.GetPayloadAsString());
    }

    [Fact]
    public async Task MapWithoutANameIsNotReported()
    {
        _game.RaiseMapStarted("");

        await _agent.AssertNothingSentAsync();
    }

    public Task DisposeAsync()
    {
        _agent.Dispose();
        return Task.CompletedTask;
    }
}
