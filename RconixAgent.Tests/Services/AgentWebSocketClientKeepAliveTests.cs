using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using RconixAgent.Config;
using RconixAgent.Protocol;
using RconixAgent.Protocol.Models;
using RconixAgent.Services;
using RconixAgent.Tests.Support;

namespace RconixAgent.Tests.Services;

/// <summary>
/// The agent reaches the server through a proxy that can stop relaying, so that a connection can go silent while it
/// stays open, as it does when the network fails or the server dies without closing it.
/// </summary>
public sealed class AgentWebSocketClientKeepAliveTests : IDisposable
{
    private static readonly TimeSpan KeepAliveInterval = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan KeepAliveTimeout = TimeSpan.FromMilliseconds(300);

    private readonly AgentServer _server = new();
    private readonly FreezableProxy _proxy;
    private readonly FakeLogger _logger = new();
    private readonly EventRecorder _registered = new();
    private readonly EventRecorder _disconnected = new();
    private readonly AgentWebSocketClient _client;

    public AgentWebSocketClientKeepAliveTests()
    {
        _proxy = new FreezableProxy(_server.Url);
        _client = new AgentWebSocketClient(new AgentConfig { ServerUrl = _proxy.Url },
            _ => Task.FromResult(new ConnectPayload { AuthToken = "token", AgentVersion = "1.0.0" }), _logger)
        {
            ReconnectDelay = TimeSpan.FromMilliseconds(100),
            KeepAliveInterval = KeepAliveInterval,
            KeepAliveTimeout = KeepAliveTimeout
        };
        _client.Registered += _registered.Handler;
        _client.Disconnected += _disconnected.Handler;
        _client.Start((_, _) => { });
    }

    [Fact]
    public async Task ConnectionWhoseServerHasGoneSilentIsDroppedAndReopened()
    {
        using ServerConnection first = await _server.AcceptRegisteredAsync();
        await _registered.NextAsync();

        _proxy.Freeze();

        await _disconnected.NextAsync();
        Assert.False(_client.IsRegistered);
        _logger.AssertLogged(LogLevel.Warning, "Lost the connection to the agent server");

        using ServerConnection second = await _server.AcceptRegisteredAsync();
        await _registered.NextAsync();
        Assert.True(_client.IsRegistered);
    }

    [Fact]
    public async Task IdleConnectionWhoseServerAnswersPingsStaysOpen()
    {
        using ServerConnection connection = await _server.AcceptRegisteredAsync();
        await _registered.NextAsync();

        // Neither side sends a message for several times as long as a silent server is given
        await Task.Delay((KeepAliveInterval + KeepAliveTimeout) * 4);

        Assert.Equal(0, _disconnected.Count);
        Assert.True(_client.IsRegistered);
        _client.Send(MessageType.PlayerChat, new PlayerChatMessagePayload { Message = "gg" });
        await connection.ReceiveAsync(MessageType.PlayerChat);
    }

    public void Dispose()
    {
        _client.Dispose();
        _proxy.Dispose();
        _server.Dispose();
    }
}
