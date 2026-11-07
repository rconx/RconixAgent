using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using RconixAgent.Config;
using RconixAgent.Protocol;
using RconixAgent.Protocol.Models;
using RconixAgent.Services;
using RconixAgent.Tests.Support;

namespace RconixAgent.Tests.Services;

public sealed class AgentWebSocketClientMessagingTests : IDisposable
{
    private readonly AgentServer _server = new();
    private readonly FakeLogger _logger = new();
    private readonly Recorder<AgentMessage> _handled = new();
    private readonly Recorder<IAgentConnection> _connections = new();
    private readonly EventRecorder _registered = new();
    private readonly AgentWebSocketClient _client;
    private Action<AgentMessage>? _beforeHandling;

    public AgentWebSocketClientMessagingTests()
    {
        _client = new AgentWebSocketClient(new AgentConfig { ServerUrl = _server.Url },
            _ => Task.FromResult(new ConnectPayload { AuthToken = "token", AgentVersion = "1.0.0" }), _logger)
        {
            ReconnectDelay = TimeSpan.FromSeconds(1)
        };
        _client.Registered += _registered.Handler;
        _client.Start((connection, message) =>
        {
            _connections.Record(connection);
            _beforeHandling?.Invoke(message);
            _handled.Record(message);
        });
    }

    [Theory]
    [InlineData(MessageType.KickPlayer)]
    [InlineData(MessageType.GrantRole)]
    [InlineData(MessageType.SetRconPassword)]
    [InlineData((MessageType)200)]
    public async Task ServerMessagesArePassedToTheHandlerUnchanged(MessageType type)
    {
        using ServerConnection connection = await _server.AcceptRegisteredAsync();

        await connection.SendAsync(new AgentMessage(-5, type, [1, 2, 3]));

        AgentMessage handled = await _handled.NextAsync();
        Assert.Equal(-5, handled.MessageId);
        Assert.Equal(type, handled.Type);
        Assert.Equal([1, 2, 3], handled.Payload);
    }

    [Fact]
    public async Task MessageSentInSeveralFramesIsReassembled()
    {
        using ServerConnection connection = await _server.AcceptRegisteredAsync();
        byte[] bytes = new AgentMessage(-6, MessageType.GrantRole, [1, 2, 3, 4]).ToBytes();

        await connection.SendRawAsync(bytes[..2], endOfMessage: false);
        await connection.SendRawAsync(bytes[2..5], endOfMessage: false);
        await connection.SendRawAsync(bytes[5..]);

        AgentMessage handled = await _handled.NextAsync();
        Assert.Equal(-6, handled.MessageId);
        Assert.Equal([1, 2, 3, 4], handled.Payload);
    }

    [Fact]
    public async Task MessageLargerThanTheReceiveBufferIsReassembled()
    {
        using ServerConnection connection = await _server.AcceptRegisteredAsync();
        byte[] payload = Enumerable.Range(0, 20_000).Select(i => (byte)i).ToArray();

        await connection.SendAsync(new AgentMessage(-7, MessageType.KickPlayer, payload));

        Assert.Equal(payload, (await _handled.NextAsync()).Payload);
    }

    [Fact]
    public async Task MessageShorterThanTheHeaderIsSkipped()
    {
        using ServerConnection connection = await _server.AcceptRegisteredAsync();

        await connection.SendRawAsync([0xFF, 0xFF]);
        await connection.SendAsync(new AgentMessage(-8, MessageType.KickPlayer));

        Assert.Equal(-8, (await _handled.NextAsync()).MessageId);
        Assert.Equal(1, _handled.Count);
        _logger.AssertLogged(LogLevel.Warning, "Received message shorter than header size (2 < 3)");
    }

    [Fact]
    public async Task MessageOfTheLargestAllowedSizeIsHandled()
    {
        using ServerConnection connection = await _server.AcceptRegisteredAsync();
        byte[] payload = new byte[AgentWebSocketClient.MaxIncomingMessageSize - AgentMessage.HeaderSize];

        await connection.SendAsync(new AgentMessage(-7, MessageType.KickPlayer, payload));

        Assert.Equal(payload.Length, (await _handled.NextAsync()).Payload.Length);
    }

    [Fact]
    public async Task MessageLargerThanTheLimitClosesTheConnection()
    {
        using (ServerConnection first = await _server.AcceptRegisteredAsync())
        {
            byte[] payload = new byte[AgentWebSocketClient.MaxIncomingMessageSize - AgentMessage.HeaderSize + 1];

            await first.SendAsync(new AgentMessage(-7, MessageType.KickPlayer, payload));

            await first.Closed;
            Assert.Equal(WebSocketCloseStatus.MessageTooBig, first.CloseStatus);
        }

        using ServerConnection second = await _server.AcceptAsync();
        await second.ReceiveAsync(MessageType.Connect);
        Assert.Equal(0, _handled.Count);
        _logger.AssertLogged(LogLevel.Warning, $"Received message larger than {AgentWebSocketClient.MaxIncomingMessageSize} bytes");
    }

    [Fact]
    public async Task TextMessageClosesTheConnection()
    {
        using (ServerConnection first = await _server.AcceptRegisteredAsync())
        {
            await first.SendRawAsync(Encoding.UTF8.GetBytes("""{"steam_id":1}"""), messageType: WebSocketMessageType.Text);

            await first.Closed;
            Assert.Equal(WebSocketCloseStatus.InvalidMessageType, first.CloseStatus);
        }

        using ServerConnection second = await _server.AcceptAsync();
        await second.ReceiveAsync(MessageType.Connect);
        Assert.Equal(0, _handled.Count);
        _logger.AssertLogged(LogLevel.Warning, "Received unsupported Text WebSocket message; closing the connection");
    }

    [Fact]
    public async Task MessagesReceivedBeforeRegistrationAreNotHandled()
    {
        using ServerConnection connection = await _server.AcceptAsync();
        AgentMessage connect = await connection.ReceiveAsync(MessageType.Connect);

        await connection.SendAsync(new AgentMessage(-1, MessageType.SetRconPassword));
        await connection.RespondAsync(connect, new ConnectResponse { Success = true });
        await connection.SendAsync(new AgentMessage(-2, MessageType.SetRconPassword));

        Assert.Equal(-2, (await _handled.NextAsync()).MessageId);
        Assert.Equal(1, _handled.Count);
        _logger.AssertLogged(LogLevel.Warning, "Ignoring message ID -1, Type SetRconPassword (15) received before the agent was registered");
    }

    [Fact]
    public async Task ResponseToARequestFromALostConnectionIsNotSentOnTheNextOne()
    {
        IAgentConnection requester;
        using (ServerConnection first = await _server.AcceptRegisteredAsync())
        {
            await _registered.NextAsync();
            await first.SendAsync(new AgentMessage(-4, MessageType.SetRconPassword));
            requester = await _connections.NextAsync();
            Assert.True(requester.IsActive);
            first.Abort();
        }

        using ServerConnection second = await _server.AcceptRegisteredAsync();
        await _registered.NextAsync();
        Assert.False(requester.IsActive);
        requester.Send(AgentMessage.CreateJson(-4, MessageType.SetRconPassword, new SetRconPasswordResponse { Success = true }));
        _client.Send(MessageType.PlayerChat, new PlayerChatMessagePayload { Message = "fresh" });

        AgentMessage next = await second.ReceiveAsync(MessageType.PlayerChat);
        Assert.Equal("fresh", next.GetPayloadAsJson<PlayerChatMessagePayload>()?.Message);
    }

    [Fact]
    public async Task MessageThatCannotBeSerializedIsDroppedWithoutClosingTheConnection()
    {
        using ServerConnection connection = await _server.AcceptRegisteredAsync();
        await _registered.NextAsync();

        _client.Send(MessageType.PlayerChat, new FailingPayload());
        _client.Send(MessageType.PlayerChat, new PlayerChatMessagePayload { Message = "next" });

        AgentMessage next = await connection.ReceiveAsync(MessageType.PlayerChat);
        Assert.Equal("next", next.GetPayloadAsJson<PlayerChatMessagePayload>()?.Message);
        Assert.Equal(WebSocketState.Open, connection.State);
        _logger.AssertLogged(LogLevel.Error, "Failed to serialize WebSocket message of type PlayerChat");
    }

    [Fact]
    public async Task FailingHandlerDoesNotCloseTheConnection()
    {
        _beforeHandling = message =>
        {
            if (message.MessageId == -9)
            {
                throw new InvalidOperationException("Handler failure");
            }
        };
        using ServerConnection connection = await _server.AcceptRegisteredAsync();

        await connection.SendAsync(new AgentMessage(-9, MessageType.KickPlayer));
        await connection.SendAsync(new AgentMessage(-10, MessageType.KickPlayer));

        Assert.Equal(-10, (await _handled.NextAsync()).MessageId);
        _logger.AssertLogged(LogLevel.Error, "Error deserializing or processing received WebSocket message");
    }

    [Fact]
    public async Task MessageIdsWrapAroundToOneAfterTheLargestPositiveId()
    {
        using ServerConnection connection = await _server.AcceptRegisteredAsync();
        await _registered.NextAsync();
        RoundInfo round = RoundInfo.FromRoundsPlayed(0, 0, 0);

        // CONNECT used ID 1
        for (int i = 2; i <= short.MaxValue + 1; i++)
        {
            await _client.SendAsync(MessageType.RoundStart, round);
        }

        for (int expectedId = 2; expectedId <= short.MaxValue; expectedId++)
        {
            Assert.Equal(expectedId, (await connection.ReceiveAsync()).MessageId);
        }
        Assert.Equal(1, (await connection.ReceiveAsync()).MessageId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SendingFromTheGameThreadOnlyQueuesTheMessage(bool awaitable)
    {
        using ServerConnection connection = await _server.AcceptRegisteredAsync();
        await _registered.NextAsync();
        using GameThread gameThread = new();
        ThreadProbe probe = new();
        int gameThreadId = 0;
        bool serializedInline = true;
        gameThread.Post(() =>
        {
            gameThreadId = Environment.CurrentManagedThreadId;
            if (awaitable)
            {
                _ = _client.SendAsync(MessageType.PlayerChat, probe);
            }
            else
            {
                _client.Send(MessageType.PlayerChat, probe);
            }
            // The sending task serializes a message right before writing it to the socket
            serializedInline = probe.SerializedOnThread == gameThreadId;
        });

        gameThread.RunWorldUpdate();

        Assert.Equal("""{"value":"probe"}""", (await connection.ReceiveAsync(MessageType.PlayerChat)).GetPayloadAsString());
        Assert.False(serializedInline);
        Assert.NotEqual(0, probe.SerializedOnThread);
        Assert.NotEqual(gameThreadId, probe.SerializedOnThread);
    }

    [Fact]
    public async Task SendAsyncCompletesWithoutSendingWhenNotRegistered()
    {
        using ServerConnection connection = await _server.AcceptAsync();
        await connection.ReceiveAsync(MessageType.Connect);
        ThreadProbe probe = new();

        await _client.SendAsync(MessageType.PlayerChat, probe).WaitAsync(AgentServer.Timeout);

        Assert.Equal(0, probe.SerializedOnThread);
    }

    [Fact]
    public async Task MessagesQueuedForALostConnectionAreNotSentOnTheNextOne()
    {
        // The sending task is held while serializing the first message, so the others are still queued once the agent
        // has opened a new connection
        using BlockingPayload blocking = new();
        using (ServerConnection first = await _server.AcceptRegisteredAsync())
        {
            await _registered.NextAsync();
            _client.Send(MessageType.PlayerChat, blocking);
            for (int i = 0; i < 100; i++)
            {
                _client.Send(MessageType.PlayerChat, new PlayerChatMessagePayload { Message = "stale" });
            }
            first.Abort();
        }

        using ServerConnection second = await _server.AcceptAsync();
        blocking.Release();
        AgentMessage connect = await second.ReceiveAsync(MessageType.Connect);
        await second.RespondAsync(connect, new ConnectResponse { Success = true });
        await _registered.NextAsync();
        _client.Send(MessageType.PlayerChat, new PlayerChatMessagePayload { Message = "fresh" });

        AgentMessage next = await second.ReceiveAsync(MessageType.PlayerChat);
        Assert.Equal("fresh", next.GetPayloadAsJson<PlayerChatMessagePayload>()?.Message);
    }

    [Fact]
    public async Task DisposeReturnsAtOnceAndCompletesTheQueuedSends()
    {
        using ServerConnection connection = await _server.AcceptRegisteredAsync();
        await _registered.NextAsync();
        Task[] sends = Enumerable.Range(0, 1000)
            .Select(_ => _client.SendAsync(MessageType.RoundStart, RoundInfo.FromRoundsPlayed(0, 0, 0)))
            .ToArray();

        Stopwatch disposing = Stopwatch.StartNew();
        _client.Dispose();
        disposing.Stop();

        await Task.WhenAll(sends).WaitAsync(AgentServer.Timeout);
        Assert.True(disposing.Elapsed < TimeSpan.FromSeconds(1), $"Dispose took {disposing.Elapsed}");
        await _client.SendAsync(MessageType.RoundStart, RoundInfo.FromRoundsPlayed(0, 0, 0)).WaitAsync(AgentServer.Timeout);
    }

    public void Dispose()
    {
        _client.Dispose();
        _server.Dispose();
    }

    /// <summary>
    /// A payload whose serialization fails.
    /// </summary>
    private sealed class FailingPayload
    {
        [JsonPropertyName("value")]
        [SuppressMessage("Performance", "CA1822:Mark members as static",
            Justification = "The serializer reads only instance properties, which is what makes the serialization fail")]
        public string Value => throw new InvalidOperationException("Serialization failure");
    }

    /// <summary>
    /// A payload whose serialization waits until released, holding the sending task.
    /// </summary>
    private sealed class BlockingPayload : IDisposable
    {
        private readonly ManualResetEventSlim _released = new();

        [JsonPropertyName("value")]
        public string Value
        {
            get
            {
                _released.Wait(AgentServer.Timeout);
                return "blocking";
            }
        }

        public void Release() => _released.Set();

        public void Dispose()
        {
            _released.Set();
            _released.Dispose();
        }
    }

    /// <summary>
    /// A payload that records the thread it was serialized on.
    /// </summary>
    private sealed class ThreadProbe
    {
        private int _serializedOnThread;

        [JsonIgnore]
        public int SerializedOnThread => Volatile.Read(ref _serializedOnThread);

        [JsonPropertyName("value")]
        public string Value
        {
            get
            {
                Volatile.Write(ref _serializedOnThread, Environment.CurrentManagedThreadId);
                return "probe";
            }
        }
    }
}
