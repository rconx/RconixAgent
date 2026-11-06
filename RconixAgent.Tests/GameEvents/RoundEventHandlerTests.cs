using NSubstitute;
using RconixAgent.Game;
using RconixAgent.Protocol;
using RconixAgent.Protocol.Models;
using RconixAgent.Tests.Support;

namespace RconixAgent.Tests.GameEvents;

public sealed class RoundEventHandlerTests : IAsyncLifetime
{
    private readonly IGameServer _game = Substitute.For<IGameServer>();
    private RegisteredClient _agent = null!;

    public async Task InitializeAsync()
    {
        _agent = await RegisteredClient.StartAsync();
        new RoundEventHandler(_game, _agent.Client).Register();
    }

    [Fact]
    public async Task StartedRoundIsReportedWithTheTeamScores()
    {
        _game.GetCurrentRound().Returns(RoundInfo.FromRoundsPlayed(12, 7, 5));

        _game.RoundStarted += Raise.Event();

        AgentMessage message = await _agent.Connection.ReceiveAsync(MessageType.RoundStart);
        Assert.Equal("""{"number":13,"ct_score":7,"t_score":5}""", message.GetPayloadAsString());
    }

    [Fact]
    public async Task RoundIsNotReportedWithoutGameRules()
    {
        _game.GetCurrentRound().Returns((RoundInfo?)null);

        _game.RoundStarted += Raise.Event();

        await _agent.AssertNothingSentAsync();
    }

    public Task DisposeAsync()
    {
        _agent.Dispose();
        return Task.CompletedTask;
    }
}
