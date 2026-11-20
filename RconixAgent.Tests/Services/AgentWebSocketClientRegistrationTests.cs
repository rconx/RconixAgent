using System.Net.WebSockets;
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
    private Func<int, CancellationToken, Task<ConnectPayload>>? _connectPayloadAsync;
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
    public async Task ConnectionIsReopenedWhenTheServerDoesNotRespondToConnectInTime()
    {
        Start(connectResponseTimeout: TimeSpan.FromSeconds(1));
        using (ServerConnection first = await _server.AcceptAsync())
        {
            await first.ReceiveAsync(MessageType.Connect);
            await first.Closed;
        }

        using ServerConnection second = await _server.AcceptAsync();
        AgentMessage connect = await second.ReceiveAsync(MessageType.Connect);

        Assert.Equal(2, connect.MessageId);
        Assert.Equal("attempt 2", connect.GetPayloadAsJson<ConnectPayload>()?.AgentVersion);
        await second.RespondAsync(connect, new ConnectResponse { Success = true });
        await _registered.NextAsync();
        _logger.AssertLogged(LogLevel.Warning, "The agent server did not respond to CONNECT within 1s, reconnecting");
    }

    [Fact]
    public async Task InvalidConnectResponseIsIgnored()
    {
        Start(connectResponseTimeout: TimeSpan.FromSeconds(1));
        using ServerConnection connection = await _server.AcceptAsync();
        AgentMessage connect = await connection.ReceiveAsync(MessageType.Connect);

        await connection.SendAsync(new AgentMessage(connect.MessageId, MessageType.Connect, Encoding.UTF8.GetBytes("not json")));

        // Left unanswered, so the connection is closed once the response timeout has passed
        await connection.Closed;
        Assert.False(_client!.IsRegistered);
        _logger.AssertLogged(LogLevel.Warning, "Received invalid CONNECT response from server: not json");
    }

    [Fact]
    public async Task ConnectPayloadThatCannotBeGatheredIsGatheredAgainOnTheNextConnection()
    {
        _connectPayload = request => request == 1
            ? throw new InvalidOperationException("The map has not loaded")
            : new ConnectPayload { AuthToken = "token", AgentVersion = $"attempt {request}" };
        Start();
        using (ServerConnection first = await _server.AcceptAsync())
        {
            await first.Closed;
        }
        using ServerConnection connection = await _server.AcceptAsync();

        AgentMessage connect = await connection.ReceiveAsync(MessageType.Connect);

        Assert.Equal("attempt 2", connect.GetPayloadAsJson<ConnectPayload>()?.AgentVersion);
        _logger.AssertLogged(LogLevel.Error, "Failed to send the CONNECT message");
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
    public async Task ConnectResponsesThatDoNotAnswerTheConnectAreIgnored()
    {
        Start();
        using ServerConnection connection = await _server.AcceptAsync();
        AgentMessage connect = await connection.ReceiveAsync(MessageType.Connect);

        await connection.SendAsync(AgentMessage.CreateJson(42, MessageType.Connect, new ConnectResponse { Message = "Invalid authentication token" }));
        await connection.SendAsync(AgentMessage.CreateJson(-1, MessageType.Connect, new ConnectResponse { Success = true, Message = "Forged" }));
        await connection.RespondAsync(connect, new ConnectResponse { Success = true, Message = "Welcome" });
        await _registered.NextAsync();

        Assert.True(_client!.IsRegistered);
        Assert.Equal(WebSocketState.Open, connection.State);
        _logger.AssertLogged(LogLevel.Warning, "Ignoring CONNECT response with ID 42");
        _logger.AssertLogged(LogLevel.Warning, "Ignoring CONNECT response with ID -1");
        _logger.AssertNotLogged("Invalid authentication token");
        _logger.AssertNotLogged("Forged");
    }

    [Fact]
    public async Task ConnectPayloadCollectionEndsWithItsConnection()
    {
        TaskCompletionSource<CancellationToken> collecting = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _connectPayloadAsync = async (request, token) =>
        {
            if (request == 1)
            {
                collecting.TrySetResult(token);
                await Task.Delay(Timeout.Infinite, token);
            }
            return new ConnectPayload { AuthToken = "token", AgentVersion = $"attempt {request}" };
        };
        Start();
        using (ServerConnection first = await _server.AcceptAsync())
        {
            CancellationToken collection = await collecting.Task.WaitAsync(AgentServer.Timeout);
            first.Abort();
            await Task.Delay(Timeout.Infinite, collection).ContinueWith(_ => { }, TaskScheduler.Default).WaitAsync(AgentServer.Timeout);
        }

        using ServerConnection second = await _server.AcceptAsync();
        AgentMessage connect = await second.ReceiveAsync(MessageType.Connect);
        Assert.Equal("attempt 2", connect.GetPayloadAsJson<ConnectPayload>()?.AgentVersion);
        await second.AssertNoMessageAsync(TimeSpan.FromMilliseconds(500));
    }

    [Fact]
    public async Task StartingAgainDoesNotOpenAnotherConnection()
    {
        Start();
        _client!.Start((_, message) => _handled.Record(message));
        using ServerConnection connection = await _server.AcceptAsync();

        await _server.AssertNoConnectionAsync(TimeSpan.FromMilliseconds(500));
    }

    private void Start(TimeSpan? connectResponseTimeout = null)
    {
        _client = new AgentWebSocketClient(new AgentConfig { ServerUrl = _server.Url }, token =>
        {
            int request = Interlocked.Increment(ref _payloadRequests);
            return _connectPayloadAsync?.Invoke(request, token) ?? Task.FromResult(_connectPayload(request));
        }, _logger)
        {
            ReconnectDelay = TimeSpan.FromSeconds(1)
        };
        if (connectResponseTimeout.HasValue)
        {
            _client.ConnectResponseTimeout = connectResponseTimeout.Value;
        }
        _client.Registered += _registered.Handler;
        _client.Start((_, message) => _handled.Record(message));
    }

    public void Dispose()
    {
        _client?.Dispose();
        _server.Dispose();
    }
}
