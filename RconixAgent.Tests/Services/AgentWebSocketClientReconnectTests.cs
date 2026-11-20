using System.Diagnostics;
using System.Net.WebSockets;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using RconixAgent.Config;
using RconixAgent.Protocol;
using RconixAgent.Protocol.Models;
using RconixAgent.Services;
using RconixAgent.Tests.Support;

namespace RconixAgent.Tests.Services;

public sealed class AgentWebSocketClientReconnectTests : IDisposable
{
    private static readonly TimeSpan NoReconnectWait = TimeSpan.FromSeconds(2.5);

    private readonly AgentServer _server = new();
    private readonly AgentServer _regionalServer = new();
    private readonly FakeLogger _logger = new();
    private readonly EventRecorder _registered = new();
    private readonly EventRecorder _disconnected = new();
    private readonly AgentConfig _config;
    private readonly AgentWebSocketClient _client;

    public AgentWebSocketClientReconnectTests()
    {
        _config = new AgentConfig { ServerUrl = _server.Url };
        _client = new AgentWebSocketClient(_config,
            _ => Task.FromResult(new ConnectPayload { AuthToken = "token", AgentVersion = "1.0.0" }), _logger)
        {
            ReconnectDelay = TimeSpan.FromSeconds(1)
        };
        _client.Registered += _registered.Handler;
        _client.Disconnected += _disconnected.Handler;
        _client.Start((_, _) => { });
    }

    public enum ConnectionLoss
    {
        Abort,
        NormalClosure,
        TryAgainLater
    }

    [Theory]
    [InlineData(ConnectionLoss.Abort)]
    [InlineData(ConnectionLoss.NormalClosure)]
    [InlineData(ConnectionLoss.TryAgainLater)]
    public async Task LostRegisteredConnectionIsReportedAndReconnectedAfterTheDelay(ConnectionLoss loss)
    {
        using (ServerConnection first = await _server.AcceptRegisteredAsync())
        {
            await _registered.NextAsync();
            await LoseAsync(first, loss);
        }
        Stopwatch sinceLoss = Stopwatch.StartNew();
        await _disconnected.NextAsync();
        Assert.False(_client.IsRegistered);

        using ServerConnection second = await _server.AcceptRegisteredAsync();
        Assert.True(sinceLoss.Elapsed >= TimeSpan.FromMilliseconds(900), $"Reconnected after {sinceLoss.Elapsed}");
        await _registered.NextAsync();
        Assert.True(_client.IsRegistered);
        Assert.Equal(1, _disconnected.Count);
    }

    [Fact]
    public async Task ServerCloseIsCompletedByTheAgent()
    {
        using ServerConnection connection = await _server.AcceptRegisteredAsync();
        await _registered.NextAsync();

        await connection.CloseAsync();

        Assert.Equal(WebSocketState.Closed, connection.State);
        _logger.AssertLogged(LogLevel.Warning, "The agent server closed the connection: NormalClosure Closed by the test");
    }

    [Fact]
    public async Task LostConnectionBeforeRegistrationIsNotReportedAsADisconnect()
    {
        using (ServerConnection first = await _server.AcceptAsync())
        {
            await first.ReceiveAsync(MessageType.Connect);
            first.Abort();
        }

        using ServerConnection second = await _server.AcceptAsync();
        await second.ReceiveAsync(MessageType.Connect);
        Assert.Equal(0, _disconnected.Count);
    }

    [Fact]
    public async Task RejectedAgentReconnectsAfterTheDelayWhenTheServerAsksForIt()
    {
        using (ServerConnection first = await _server.AcceptAsync())
        {
            AgentMessage connect = await first.ReceiveAsync(MessageType.Connect);
            await first.RespondAsync(connect,
                new ConnectResponse { Message = "Rconix is temporarily unavailable", ShouldReconnect = true });
            await first.Closed;
        }
        Stopwatch sinceRejection = Stopwatch.StartNew();

        using ServerConnection second = await _server.AcceptAsync();
        await second.ReceiveAsync(MessageType.Connect);
        Assert.True(sinceRejection.Elapsed >= TimeSpan.FromMilliseconds(900), $"Reconnected after {sinceRejection.Elapsed}");
        Assert.Equal(0, _registered.Count);
        Assert.Equal(0, _disconnected.Count);
        _logger.AssertLogged(LogLevel.Warning, "Server: Rconix is temporarily unavailable");
    }

    [Fact]
    public async Task RejectedAgentStopsWhenTheServerDoesNotAskToReconnect()
    {
        using ServerConnection connection = await _server.AcceptAsync();
        AgentMessage connect = await connection.ReceiveAsync(MessageType.Connect);

        await connection.RespondAsync(connect, new ConnectResponse { Message = "Invalid authentication token" });

        await connection.Closed;
        await _server.AssertNoConnectionAsync(NoReconnectWait);
        _logger.AssertLogged(LogLevel.Warning, "Server: Invalid authentication token");
        _logger.AssertLogged(LogLevel.Error, "The agent will not reconnect until the plugin is reloaded");
    }

    [Fact]
    public async Task RedirectReconnectsImmediatelyAndStaysWithTheNewServerAfterwards()
    {
        // The configured delay would outlast the test, so a reconnect must skip it
        _client.ReconnectDelay = TimeSpan.FromSeconds(60);
        using (ServerConnection bootstrap = await _server.AcceptAsync())
        {
            AgentMessage connect = await bootstrap.ReceiveAsync(MessageType.Connect);
            await bootstrap.RespondAsync(connect, new ConnectResponse { RedirectUrl = _regionalServer.Url, ShouldReconnect = true });
            await bootstrap.Closed;
        }

        using (ServerConnection regional = await _regionalServer.AcceptRegisteredAsync())
        {
            await _registered.NextAsync();
            _client.ReconnectDelay = TimeSpan.FromSeconds(1);
            regional.Abort();
        }

        using ServerConnection reconnected = await _regionalServer.AcceptAsync();
        await reconnected.ReceiveAsync(MessageType.Connect);
        Assert.Equal(_server.Url, _config.ServerUrl);
        _logger.AssertLogged(LogLevel.Information, $"Server requested a redirect to {_regionalServer.Url}");
    }

    [Theory]
    [InlineData("not a URL")]
    [InlineData("/cs2/cssharp")]
    [InlineData("https://agent.rconix.gg/cs2/cssharp")]
    [InlineData("")]
    public async Task InvalidRedirectReconnectsToTheSameServerAfterTheDelay(string redirectUrl)
    {
        using (ServerConnection first = await _server.AcceptAsync())
        {
            AgentMessage connect = await first.ReceiveAsync(MessageType.Connect);
            await first.RespondAsync(connect, new ConnectResponse { RedirectUrl = redirectUrl, ShouldReconnect = true });
            await first.Closed;
        }
        Stopwatch sinceRejection = Stopwatch.StartNew();

        using ServerConnection second = await _server.AcceptAsync();
        await second.ReceiveAsync(MessageType.Connect);
        Assert.True(sinceRejection.Elapsed >= TimeSpan.FromMilliseconds(900), $"Reconnected after {sinceRejection.Elapsed}");
    }

    [Fact]
    public async Task RedirectWithoutReconnectStopsTheAgent()
    {
        using ServerConnection connection = await _server.AcceptAsync();
        AgentMessage connect = await connection.ReceiveAsync(MessageType.Connect);

        await connection.RespondAsync(connect, new ConnectResponse { RedirectUrl = _regionalServer.Url });

        await connection.Closed;
        await Task.WhenAll(_server.AssertNoConnectionAsync(NoReconnectWait), _regionalServer.AssertNoConnectionAsync(NoReconnectWait));
    }

    [Fact]
    public async Task DisposeClosesTheConnectionAndStopsReconnecting()
    {
        using ServerConnection connection = await _server.AcceptRegisteredAsync();
        await _registered.NextAsync();

        _client.Dispose();
        _client.Dispose();
        _client.Send(MessageType.PlayerChat, new PlayerChatMessagePayload { Message = "gg" });

        await connection.Closed;
        await _disconnected.NextAsync();
        await _server.AssertNoConnectionAsync(NoReconnectWait);
    }

    private static async Task LoseAsync(ServerConnection connection, ConnectionLoss loss)
    {
        switch (loss)
        {
            case ConnectionLoss.Abort:
                connection.Abort();
                break;
            case ConnectionLoss.NormalClosure:
                await connection.CloseAsync();
                break;
            case ConnectionLoss.TryAgainLater:
                await connection.CloseAsync((WebSocketCloseStatus)1013);
                break;
        }
    }

    public void Dispose()
    {
        _client.Dispose();
        _server.Dispose();
        _regionalServer.Dispose();
    }
}
