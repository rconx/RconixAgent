using System.Collections.Concurrent;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using RconixAgent.Config;
using RconixAgent.Game;
using RconixAgent.Handlers;
using RconixAgent.Protocol;
using RconixAgent.Protocol.Models;
using RconixAgent.Tests.Support;

namespace RconixAgent.Tests.Handlers;

/// <summary>
/// Requests are validated off the game thread; the game thread only runs while a test runs a world update.
/// </summary>
public sealed class RconCommandHandlerTests : IDisposable
{
    private const string InvalidPasswordResponse =
        """{"success":false,"error":"The password must have at most 64 printable characters without spaces, quotes or semicolons"}""";

    private readonly GameThread _gameThread = new();
    private readonly IGameServer _game;
    private readonly TestConnection _connection = new();
    private readonly FakeLogger _logger = new();
    private bool _writtenOffTheGameThread;

    public RconCommandHandlerTests()
    {
        _game = TestGameServer.Create(_gameThread);
        _game.When(game => game.SetConVar(Arg.Any<string>(), Arg.Any<string>()))
            .Do(_ => _writtenOffTheGameThread |= !_gameThread.IsCurrent);
    }

    [Theory]
    [InlineData("Xv8q-2LmT-r9Wd-Kp4z")]
    [InlineData("!#$%&()*+,-./0123456789:<=>?@ABCDEFGHIJKLMNOPQRSTUVWXYZ[\\]^_`")]
    [InlineData("abcdefghijklmnopqrstuvwxyz{|}~")]
    [InlineData("xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx")]
    public void PasswordIsWrittenOnTheGameThreadAndConfirmedWithTheRequestMessageId(string password)
    {
        Change(new AgentConfig(), -7, Json(password));

        _game.Received(1).SetConVar("rcon_password", password);
        AgentMessage response = Assert.Single(_connection.Sent);
        Assert.Equal(-7, response.MessageId);
        Assert.Equal(MessageType.SetRconPassword, response.Type);
        Assert.Equal("""{"success":true}""", response.GetPayloadAsString());
        _logger.AssertLogged(LogLevel.Information, "rcon_password was changed by the panel");
    }

    [Fact]
    public void EmptyPasswordTurnsRconOff()
    {
        Change(new AgentConfig(), -7, Json(""));

        _game.Received(1).SetConVar("rcon_password", "");
        Assert.Equal("""{"success":true}""", Assert.Single(_connection.Sent).GetPayloadAsString());
        _logger.AssertLogged(LogLevel.Information, "rcon_password was cleared by the panel, RCON is off");
    }

    [Theory]
    [InlineData("Xv8q-2LmT-r9Wd-Kp4z")]
    [InlineData("with space")]
    public void PasswordIsNotChangedWhileRconManagementIsDisabled(string password)
    {
        Refuse(new AgentConfig { RconServerManagementEnabled = false }, -8, Json(password));

        _game.DidNotReceiveWithAnyArgs().SetConVar(default!, default!);
        AgentMessage response = Assert.Single(_connection.Sent);
        Assert.Equal(-8, response.MessageId);
        Assert.Equal("""{"success":false,"error":"RCON server management is disabled in the agent config"}""",
            response.GetPayloadAsString());
        _logger.AssertLogged(LogLevel.Warning, "Refused to change rcon_password: RconServerManagementEnabled is off");
    }

    [Theory]
    [InlineData("with space")]
    [InlineData("with\"quote")]
    [InlineData("it's")]
    [InlineData("semi;colon")]
    [InlineData("tab\t")]
    [InlineData("new\nline")]
    [InlineData("delete\u007F")]
    [InlineData("кириллица")]
    [InlineData("xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx")]
    public void PasswordThatCannotBeWrittenSafelyIsRefused(string password)
    {
        Refuse(new AgentConfig(), -9, Json(password));

        _game.DidNotReceiveWithAnyArgs().SetConVar(default!, default!);
        AgentMessage response = Assert.Single(_connection.Sent);
        Assert.Equal(-9, response.MessageId);
        Assert.Equal(InvalidPasswordResponse, response.GetPayloadAsString());
        _logger.AssertLogged(LogLevel.Warning, "Refused to change rcon_password: the requested password is invalid");
    }

    [Theory]
    [InlineData("""{"password":null}""")]
    [InlineData("""{"password":12345}""")]
    [InlineData("{}")]
    [InlineData("not json")]
    [InlineData("")]
    public void RequestWithoutAPasswordIsRefused(string payload)
    {
        Refuse(new AgentConfig(), -9, payload);

        _game.DidNotReceiveWithAnyArgs().SetConVar(default!, default!);
        Assert.Equal(InvalidPasswordResponse, Assert.Single(_connection.Sent).GetPayloadAsString());
    }

    [Fact]
    public void FailedWriteIsReported()
    {
        InvalidOperationException failure = new("The rcon_password convar does not exist");
        _game.When(game => game.SetConVar("rcon_password", Arg.Any<string>())).Throw(failure);

        Change(new AgentConfig(), -10, Json("Xv8q-2LmT"));

        AgentMessage response = Assert.Single(_connection.Sent);
        Assert.Equal(-10, response.MessageId);
        Assert.Equal("""{"success":false,"error":"Failed to change rcon_password"}""", response.GetPayloadAsString());
        Assert.Same(failure, Assert.Single(_logger.Collector.GetSnapshot(), record => record.Level == LogLevel.Error).Exception);
    }

    [Fact]
    public void PasswordQueuedForALostConnectionIsNotWrittenOrAnswered()
    {
        Handle(new AgentConfig(), -7, Json("Xv8q-2LmT"));
        _connection.Lose();
        _gameThread.RunWorldUpdate();

        _game.DidNotReceiveWithAnyArgs().SetConVar(default!, default!);
        Assert.Empty(_connection.Sent);
        _logger.AssertLogged(LogLevel.Warning, "Did not change rcon_password: the connection that requested it was lost");
    }

    /// <summary>
    /// Handles a valid request: the convar write runs on the game thread, and the response follows it there.
    /// </summary>
    private void Change(AgentConfig config, short messageId, string payload)
    {
        Handle(config, messageId, payload);
        Assert.Equal(1, _gameThread.PendingCount);
        Assert.DoesNotContain(_game.ReceivedCalls(), call => call.GetMethodInfo().Name == nameof(IGameServer.SetConVar));
        Assert.Empty(_connection.Sent);

        _gameThread.RunWorldUpdate();

        Assert.False(_writtenOffTheGameThread);
    }

    /// <summary>
    /// Handles a refused request, which is answered at once without the game thread.
    /// </summary>
    private void Refuse(AgentConfig config, short messageId, string payload)
    {
        Handle(config, messageId, payload);

        Assert.Equal(0, _gameThread.PendingCount);
    }

    private void Handle(AgentConfig config, short messageId, string payload)
    {
        RconCommandHandler handler = new(config, _game, _logger);
        handler.HandleSetRconPassword(_connection, new AgentMessage(messageId, MessageType.SetRconPassword, Encoding.UTF8.GetBytes(payload)));
    }

    public void Dispose() => _gameThread.Dispose();

    private static string Json(string password) => AgentMessage
        .CreateJson(0, MessageType.SetRconPassword, new SetRconPasswordRequest { Password = password })
        .GetPayloadAsString();
}
