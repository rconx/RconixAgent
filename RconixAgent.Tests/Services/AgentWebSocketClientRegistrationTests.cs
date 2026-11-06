using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using RconixAgent.Config;
using RconixAgent.Protocol;
using RconixAgent.Protocol.Models;
using RconixAgent.Services;
using RconixAgent.Tests.Support;

namespace RconixAgent.Tests.Services;

public sealed class AgentWebSocketClientRegistrationTests : IDisposable
{
    private readonly AgentServer _server = new();
    private readonly FakeLogger _logger = new();
    private readonly Recorder<AgentMessage> _handled = new();
    private readonly EventRecorder _registered = new();
    private int _payloadRequests;
    private Func<int, ConnectPayload> _connectPayload = request => new ConnectPayload { AuthToken = "token", AgentVersion = $"attempt {request}" };
    private AgentWebSocketClient? _client;

    [Fact]
    public async Task ClientConnectsToTheConfiguredServerAndSendsConnect()
    {
        Start();
        using ServerConnection connection = await _server.AcceptAsync();

        AgentMessage connect = await connection.ReceiveAsync(MessageType.Connect);

        Assert.Equal(1, connect.MessageId);
        ConnectPayload? payload = connect.GetPayloadAsJson<ConnectPayload>();
        Assert.Equal("token", payload?.AuthToken);
        Assert.Equal("attempt 1", payload?.AgentVersion);
        Assert.False(_client!.IsRegistered);
    }

    [Fact]
    public async Task SuccessfulConnectResponseRegistersTheAgent()
    {
        Start();
        using ServerConnection connection = await _server.AcceptAsync();
        AgentMessage connect = await connection.ReceiveAsync(MessageType.Connect);

        await connection.RespondAsync(connect, new ConnectResponse { Success = true, Message = "Welcome to Rconix" });
        await _registered.NextAsync();

        Assert.True(_client!.IsRegistered);
        _logger.AssertLogged(LogLevel.Information, "Server: Welcome to Rconix");
    }

    [Fact]
    public async Task ConnectIsSentAgainWhenTheServerDoesNotRespondInTime()
    {
        Start(new AgentConfig { ConnectResponseTimeoutSeconds = 1 });
        using ServerConnection connection = await _server.AcceptAsync();
        await connection.ReceiveAsync(MessageType.Connect);

        AgentMessage retry = await connection.ReceiveAsync(MessageType.Connect);

        Assert.Equal(2, retry.MessageId);
        Assert.Equal("attempt 2", retry.GetPayloadAsJson<ConnectPayload>()?.AgentVersion);
    }

    [Fact]
    public async Task InvalidConnectResponseIsIgnored()
    {
        Start(new AgentConfig { ConnectResponseTimeoutSeconds = 1 });
        using ServerConnection connection = await _server.AcceptAsync();
        AgentMessage connect = await connection.ReceiveAsync(MessageType.Connect);

        await connection.SendAsync(new AgentMessage(connect.MessageId, MessageType.Connect, Encoding.UTF8.GetBytes("not json")));

        await connection.ReceiveAsync(MessageType.Connect);
        Assert.False(_client!.IsRegistered);
        _logger.AssertLogged(LogLevel.Warning, "Received invalid CONNECT response from server: not json");
    }

    [Fact]
    public async Task ConnectPayloadThatCannotBeGatheredIsRetried()
    {
        _connectPayload = request => request == 1
            ? throw new InvalidOperationException("The map has not loaded")
            : new ConnectPayload { AuthToken = "token", AgentVersion = $"attempt {request}" };
        Start(new AgentConfig { ConnectResponseTimeoutSeconds = 1 });
        using ServerConnection connection = await _server.AcceptAsync();

        AgentMessage connect = await connection.ReceiveAsync(MessageType.Connect);

        Assert.Equal("attempt 2", connect.GetPayloadAsJson<ConnectPayload>()?.AgentVersion);
        _logger.AssertLogged(LogLevel.Error, "Failed to send CONNECTION message");
    }

    [Fact]
    public async Task MessagesAreSentOnlyOnceRegisteredAndNumberedAfterConnect()
    {
        Start();
        using ServerConnection connection = await _server.AcceptAsync();
        AgentMessage connect = await connection.ReceiveAsync(MessageType.Connect);

        _client!.Send(MessageType.PlayerChat, new PlayerChatMessagePayload { Message = "before registration" });
        await _client.SendAsync(new AgentMessage(-3, MessageType.SetRconPassword));
        await connection.RespondAsync(connect, new ConnectResponse { Success = true });
        await _registered.NextAsync();
        await _client.SendAsync(MessageType.PlayerChat, new PlayerChatMessagePayload { Message = "first" });
        await _client.SendAsync(MessageType.RoundStart, RoundInfo.FromRoundsPlayed(0, 0, 0));

        AgentMessage first = await connection.ReceiveAsync(MessageType.PlayerChat);
        Assert.Equal(2, first.MessageId);
        Assert.Equal("first", first.GetPayloadAsJson<PlayerChatMessagePayload>()?.Message);
        Assert.Equal(3, (await connection.ReceiveAsync(MessageType.RoundStart)).MessageId);
    }

    [Fact]
    public async Task ResponsesKeepTheMessageIdOfTheRequest()
    {
        Start();
        using ServerConnection connection = await _server.AcceptRegisteredAsync();
        await _registered.NextAsync();

        _client!.Send(AgentMessage.CreateJson(-7, MessageType.SetRconPassword, new SetRconPasswordResponse { Success = true }));

        AgentMessage response = await connection.ReceiveAsync(MessageType.SetRconPassword);
        Assert.Equal(-7, response.MessageId);
        Assert.Equal("""{"success":true}""", response.GetPayloadAsString());
    }

    [Fact]
    public async Task ConnectResponsesAfterRegistrationAreIgnored()
    {
        Start();
        using ServerConnection connection = await _server.AcceptAsync();
        AgentMessage connect = await connection.ReceiveAsync(MessageType.Connect);
        await connection.RespondAsync(connect, new ConnectResponse { Success = true });
        await connection.RespondAsync(connect, new ConnectResponse { Success = true });
        await connection.RespondAsync(connect, new ConnectResponse { Message = "Invalid authentication token" });
        await connection.SendAsync(new AgentMessage(-1, MessageType.KickPlayer));

        await _handled.NextAsync();

        Assert.Equal(1, _registered.Count);
        Assert.True(_client!.IsRegistered);
        _logger.AssertNotLogged("Invalid authentication token");
    }

    [Fact]
    public async Task FailingRegisteredHandlerDoesNotAffectTheConnection()
    {
        Start();
        _client!.Registered += (_, _) => throw new InvalidOperationException("Handler failure");
        using ServerConnection connection = await _server.AcceptRegisteredAsync();
        await _registered.NextAsync();

        _client.Send(MessageType.PlayerChat, new PlayerChatMessagePayload { Message = "gg" });

        await connection.ReceiveAsync(MessageType.PlayerChat);
        Assert.True(_client.IsRegistered);
        _logger.AssertLogged(LogLevel.Error, "Unhandled exception in Registered event handler");
    }

    [Fact]
    public async Task StartingAgainDoesNotOpenAnotherConnection()
    {
        Start();
        _client!.Start(_handled.Record);
        using ServerConnection connection = await _server.AcceptAsync();

        await _server.AssertNoConnectionAsync(TimeSpan.FromMilliseconds(500));
    }

    private void Start(AgentConfig? config = null)
    {
        config ??= new AgentConfig();
        config.ServerUrl = _server.Url;
        _client = new AgentWebSocketClient(config, _ =>
        {
            int request = Interlocked.Increment(ref _payloadRequests);
            return Task.FromResult(_connectPayload(request));
        }, _logger);
        _client.Registered += _registered.Handler;
        _client.Start(_handled.Record);
    }

    public void Dispose()
    {
        _client?.Dispose();
        _server.Dispose();
    }
}
