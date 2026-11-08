using Microsoft.Extensions.Logging.Abstractions;
using RconixAgent.Config;
using RconixAgent.Protocol;
using RconixAgent.Protocol.Models;
using RconixAgent.Services;
using RconixAgent.Tests.Support;

namespace RconixAgent.Tests.Services;

/// <summary>
/// Agent-initiated requests, whose responses keep the request's message ID and type.
/// </summary>
public sealed class AgentWebSocketClientRequestTests : IDisposable
{
    private static readonly TimeSpan LongTimeout = AgentServer.Timeout;

    private readonly AgentServer _server = new();
    private readonly Recorder<AgentMessage> _handled = new();
    private readonly EventRecorder _registered = new();
    private readonly AgentWebSocketClient _client;

    public AgentWebSocketClientRequestTests()
    {
        _client = new AgentWebSocketClient(new AgentConfig { ServerUrl = _server.Url },
            _ => Task.FromResult(new ConnectPayload { AuthToken = "token", AgentVersion = "1.0.0" }), NullLogger.Instance)
        {
            ReconnectDelay = TimeSpan.FromSeconds(1)
        };
        _client.Registered += _registered.Handler;
        _client.Start((_, message) => _handled.Record(message));
    }

    [Fact]
    public async Task ResponseCompletesTheRequestInsteadOfReachingTheHandler()
    {
        using ServerConnection connection = await RegisteredConnectionAsync();

        Task<AgentMessage> response = _client.RequestAsync(MessageType.AdminKickPlayer, Kick(), LongTimeout);
        AgentMessage request = await connection.ReceiveAsync(MessageType.AdminKickPlayer);
        Assert.True(request.MessageId > 0);
        Assert.Equal(76561198000000001UL, request.GetPayloadAsJson<AdminKickPlayerRequest>()!.SteamId);
        await connection.RespondAsync(request, new AdminKickPlayerResponse { Success = true });

        AgentMessage answered = await response.WaitAsync(AgentServer.Timeout);
        Assert.Equal(request.MessageId, answered.MessageId);
        Assert.True(answered.GetPayloadAsJson<AdminKickPlayerResponse>()!.Success);
        Assert.Equal(0, _handled.Count);
    }

    [Fact]
    public async Task ConcurrentRequestsAreMatchedByMessageId()
    {
        using ServerConnection connection = await RegisteredConnectionAsync();

        Task<AgentMessage> first = _client.RequestAsync(MessageType.AdminKickPlayer, Kick(), LongTimeout);
        Task<AgentMessage> second = _client.RequestAsync(MessageType.AdminKickPlayer, Kick(), LongTimeout);
        AgentMessage firstRequest = await connection.ReceiveAsync(MessageType.AdminKickPlayer);
        AgentMessage secondRequest = await connection.ReceiveAsync(MessageType.AdminKickPlayer);

        await connection.RespondAsync(secondRequest, new AdminKickPlayerResponse { Success = false });
        await connection.RespondAsync(firstRequest, new AdminKickPlayerResponse { Success = true });

        Assert.True((await first.WaitAsync(AgentServer.Timeout)).GetPayloadAsJson<AdminKickPlayerResponse>()!.Success);
        Assert.False((await second.WaitAsync(AgentServer.Timeout)).GetPayloadAsJson<AdminKickPlayerResponse>()!.Success);
    }

    [Fact]
    public async Task ResponseOfAnotherTypeStillCompletesTheRequest()
    {
        using ServerConnection connection = await RegisteredConnectionAsync();

        Task<AgentMessage> response = _client.RequestAsync(MessageType.AdminKickPlayer, Kick(), LongTimeout);
        AgentMessage request = await connection.ReceiveAsync(MessageType.AdminKickPlayer);
        await connection.SendAsync(new AgentMessage(request.MessageId, MessageType.GrantRole, [1]));

        AgentMessage answered = await response.WaitAsync(AgentServer.Timeout);
        Assert.Equal(MessageType.GrantRole, answered.Type);
        Assert.Equal(0, _handled.Count);
    }

    [Fact]
    public async Task RequestFailsAtOnceWhenTheAgentIsNotRegistered()
    {
        _client.Dispose();

        await Assert.ThrowsAsync<AgentNotConnectedException>(() =>
            _client.RequestAsync(MessageType.AdminKickPlayer, Kick(), LongTimeout));
    }

    [Fact]
    public async Task RequestTimesOutWithoutAResponse()
    {
        using ServerConnection connection = await RegisteredConnectionAsync();

        Task<AgentMessage> response = _client.RequestAsync(MessageType.AdminBanPlayer, new AdminBanPlayerRequest(),
            TimeSpan.FromMilliseconds(200));
        await connection.ReceiveAsync(MessageType.AdminBanPlayer);

        await Assert.ThrowsAsync<TimeoutException>(() => response.WaitAsync(AgentServer.Timeout));
    }

    [Fact]
    public async Task LateResponseIsIgnored()
    {
        using ServerConnection connection = await RegisteredConnectionAsync();

        Task<AgentMessage> response = _client.RequestAsync(MessageType.AdminKickPlayer, Kick(), TimeSpan.FromMilliseconds(200));
        AgentMessage request = await connection.ReceiveAsync(MessageType.AdminKickPlayer);
        await Assert.ThrowsAsync<TimeoutException>(() => response.WaitAsync(AgentServer.Timeout));
        await connection.RespondAsync(request, new AdminKickPlayerResponse { Success = true });
        await connection.SendAsync(new AgentMessage(-9, MessageType.GrantRole, [1]));

        // Messages are handled in order, so the late response would have reached the handler first
        Assert.Equal(-9, (await _handled.NextAsync()).MessageId);
        Assert.Equal(1, _handled.Count);
    }

    [Fact]
    public async Task MessageWithAPositiveIdIsNeverPassedToTheHandler()
    {
        using ServerConnection connection = await RegisteredConnectionAsync();

        await connection.SendAsync(new AgentMessage(7, MessageType.KickPlayer, [1]));
        await connection.SendAsync(new AgentMessage(-7, MessageType.KickPlayer, [1]));

        Assert.Equal(-7, (await _handled.NextAsync()).MessageId);
        Assert.Equal(1, _handled.Count);
    }

    [Fact]
    public async Task RequestFailsWhenTheConnectionIsLostBeforeTheResponse()
    {
        using ServerConnection connection = await RegisteredConnectionAsync();

        Task<AgentMessage> response = _client.RequestAsync(MessageType.AdminKickPlayer, Kick(), LongTimeout);
        await connection.ReceiveAsync(MessageType.AdminKickPlayer);
        connection.Abort();

        await Assert.ThrowsAsync<AgentNotConnectedException>(() => response.WaitAsync(AgentServer.Timeout));
    }

    [Fact]
    public async Task ResponseOnALaterConnectionIsIgnored()
    {
        Task<AgentMessage> response;
        AgentMessage request;
        using (ServerConnection first = await RegisteredConnectionAsync())
        {
            response = _client.RequestAsync(MessageType.AdminKickPlayer, Kick(), LongTimeout);
            request = await first.ReceiveAsync(MessageType.AdminKickPlayer);
            first.Abort();
        }

        await Assert.ThrowsAsync<AgentNotConnectedException>(() => response.WaitAsync(AgentServer.Timeout));
        using ServerConnection second = await RegisteredConnectionAsync();
        await second.RespondAsync(request, new AdminKickPlayerResponse { Success = true });
        await second.SendAsync(new AgentMessage(-9, MessageType.GrantRole, [1]));

        Assert.Equal(-9, (await _handled.NextAsync()).MessageId);
        Assert.Equal(1, _handled.Count);
    }

    private async Task<ServerConnection> RegisteredConnectionAsync()
    {
        ServerConnection connection = await _server.AcceptRegisteredAsync();
        await _registered.NextAsync();
        return connection;
    }

    private static AdminKickPlayerRequest Kick() => new()
    {
        ActorSteamId = 76561198000000002,
        SteamId = 76561198000000001,
        Nickname = "PlayerOne"
    };

    public void Dispose()
    {
        _client.Dispose();
        _server.Dispose();
    }
}
