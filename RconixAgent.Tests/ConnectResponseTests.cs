using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Reflection;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using RconixAgent.Config;
using RconixAgent.Protocol;
using RconixAgent.Protocol.Models;
using RconixAgent.Services;

namespace RconixAgent.Tests;

public class ConnectResponseTests
{
    [Fact]
    public void RedirectUrlIsDeserialized()
    {
        ConnectResponse? response = JsonSerializer.Deserialize<ConnectResponse>(
            """{"success":false,"redirect_url":"wss://fra.agent.rconix.gg/cs2/cssharp"}""");
        Assert.Equal("wss://fra.agent.rconix.gg/cs2/cssharp", response!.RedirectUrl);
    }

    [Theory]
    [InlineData("wss://fra.agent.rconix.gg/cs2/cssharp", true)]
    [InlineData("wss://fra.agent.rconix.gg:8443/cs2/cssharp", true)]
    [InlineData("ws://fra.agent.rconix.gg/cs2/cssharp", false)]
    [InlineData("https://fra.agent.rconix.gg/cs2/cssharp", false)]
    [InlineData("/cs2/cssharp", false)]
    [InlineData("", false)]
    [InlineData(" ", false)]
    [InlineData("not a URL", false)]
    [InlineData(" wss://fra.agent.rconix.gg/cs2/cssharp ", false)]
    [InlineData("wss://", false)]
    [InlineData("wss://user:password@fra.agent.rconix.gg/cs2/cssharp", false)]
    [InlineData("wss://fra.agent.rconix.gg/cs2/cssharp#fragment", false)]
    [InlineData("wss://bootstrap.agent.rconix.gg/cs2/cssharp", false)]
    public void RedirectIsValidatedAndNeverCancelsLifetime(string redirect, bool accepted)
    {
        AgentConfig config = new AgentConfig { ServerUrl = "wss://bootstrap.agent.rconix.gg/cs2/cssharp" };
        using AgentWebSocketClient client = CreateClient(config);
        Handle(client, new ConnectResponse { RedirectUrl = redirect, Error = "Invalid authentication token" });

        Assert.False(Lifetime(client).IsCancellationRequested);
        Assert.False(client.IsRegistered);
        Assert.Equal(accepted ? new Uri(redirect) : null, Field<Uri?>(client, "_redirectUri"));
        Assert.Equal("wss://bootstrap.agent.rconix.gg/cs2/cssharp", config.ServerUrl);
    }

    [Theory]
    [InlineData("Invalid authentication token", true)]
    [InlineData("Already authenticated with a different authentication token.", true)]
    [InlineData("Internal server error", false)]
    [InlineData("Service unavailable", false)]
    [InlineData(null, false)]
    public void OnlyAuthenticationRejectionCancelsLifetime(string? error, bool permanent)
    {
        using AgentWebSocketClient client = CreateClient(new AgentConfig());
        Handle(client, new ConnectResponse { Error = error });
        Assert.Equal(permanent, Lifetime(client).IsCancellationRequested);
        Assert.False(client.IsRegistered);
    }

    [Fact]
    public void RedirectCanUpgradeToTlsAndInvalidRedirectKeepsTheSelectedRegion()
    {
        using AgentWebSocketClient client = CreateClient(new AgentConfig { ServerUrl = "ws://bootstrap.example/cs2/cssharp" });
        Handle(client, new ConnectResponse { RedirectUrl = "wss://regional.example/cs2/cssharp" });
        Handle(client, new ConnectResponse { RedirectUrl = "ws://other.example/cs2/cssharp" });
        Assert.Equal(new Uri("wss://regional.example/cs2/cssharp"), Field<Uri?>(client, "_redirectUri"));
        Assert.False(Lifetime(client).IsCancellationRequested);
    }

    [Fact]
    public void SuccessRegistersOnceAndIgnoresLateResponses()
    {
        using AgentWebSocketClient client = CreateClient(new AgentConfig());
        int registrations = 0;
        client.Registered += (_, _) => registrations++;
        Handle(client, new ConnectResponse { Success = true });
        Handle(client, new ConnectResponse { Error = "Invalid authentication token" });
        Assert.True(client.IsRegistered);
        Assert.Equal(1, registrations);
        Assert.False(Lifetime(client).IsCancellationRequested);
    }

    [Fact]
    public async Task RedirectReconnectsAndKeepsRegionalEndpointAfterDisconnect()
    {
        using TestServer bootstrap = new TestServer();
        using TestServer regional = new TestServer();
        AgentConfig config = new AgentConfig { ServerUrl = bootstrap.Url, ReconnectDelaySeconds = 1 };
        using AgentWebSocketClient client = CreateClient(config);
        TaskCompletionSource registered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        client.Registered += (_, _) => registered.TrySetResult();
        client.Start(null!);

        using (WebSocket first = await bootstrap.AcceptAsync())
        {
            await ReadConnectAsync(first);
            await ReplyAsync(first, new ConnectResponse { RedirectUrl = regional.Url });
            // No close frame: the agent must leave the old socket on its own.
            using WebSocket second = await regional.AcceptAsync();
            await ReadConnectAsync(second);
            await ReplyAsync(second, new ConnectResponse { Success = true });
            await registered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.True(client.IsRegistered);
            second.Abort();
        }

        using WebSocket third = await regional.AcceptAsync();
        await ReadConnectAsync(third);
        Assert.Equal(bootstrap.Url, config.ServerUrl);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TransientFailureReconnectsWithoutDisablingClient(bool closeWithTryAgainLater)
    {
        using TestServer server = new TestServer();
        using AgentWebSocketClient client = CreateClient(new AgentConfig { ServerUrl = server.Url, ReconnectDelaySeconds = 1 });
        client.Start(null!);
        using WebSocket first = await server.AcceptAsync();
        await ReadConnectAsync(first);
        if (closeWithTryAgainLater)
        {
            using CancellationTokenSource timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await first.CloseOutputAsync((WebSocketCloseStatus)1013, "Try again later", timeout.Token);
        }
        else
        {
            await ReplyAsync(first, new ConnectResponse { Error = "Internal server error" });
        }
        using WebSocket second = await server.AcceptAsync();
        await ReadConnectAsync(second);
        Assert.False(Lifetime(client).IsCancellationRequested);
    }

    private static AgentWebSocketClient CreateClient(AgentConfig config) => new(config,
        () => Task.FromResult(new ConnectPayload { AuthToken = "test-token", AgentVersion = "test" }),
        NullLogger.Instance);

    private static void Handle(AgentWebSocketClient client, ConnectResponse response) =>
        typeof(AgentWebSocketClient).GetMethod("HandleConnectResponse", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(client, [AgentMessage.CreateJson(1, MessageType.Connect, response)]);

    private static T Field<T>(AgentWebSocketClient client, string name) =>
        (T)typeof(AgentWebSocketClient).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(client)!;

    private static CancellationToken Lifetime(AgentWebSocketClient client) => Field<CancellationToken>(client, "_lifetimeToken");

    private static async Task ReadConnectAsync(WebSocket socket)
    {
        using CancellationTokenSource timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using MemoryStream stream = new MemoryStream();
        byte[] buffer = new byte[8192];
        WebSocketReceiveResult result;
        do
        {
            result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), timeout.Token);
            Assert.Equal(WebSocketMessageType.Binary, result.MessageType);
            stream.Write(buffer, 0, result.Count);
        } while (!result.EndOfMessage);
        AgentMessage message = AgentMessage.FromBytes(stream.ToArray());
        Assert.Equal(MessageType.Connect, message.Type);
        Assert.Equal("test-token", message.GetPayloadAsJsonSafe<ConnectPayload>()!.AuthToken);
    }

    private static async Task ReplyAsync(WebSocket socket, ConnectResponse response)
    {
        using CancellationTokenSource timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await socket.SendAsync(new ArraySegment<byte>(AgentMessage.CreateJson(1, MessageType.Connect, response).ToBytes()),
            WebSocketMessageType.Binary, true, timeout.Token);
    }

    private sealed class TestServer : IDisposable
    {
        private readonly HttpListener _listener = new();
        public string Url { get; }

        public TestServer()
        {
            using TcpListener portReservation = new TcpListener(IPAddress.Loopback, 0);
            portReservation.Start();
            int port = ((IPEndPoint)portReservation.LocalEndpoint).Port;
            portReservation.Stop();
            _listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            _listener.Start();
            Url = $"ws://127.0.0.1:{port}/cs2/cssharp";
        }

        public async Task<WebSocket> AcceptAsync()
        {
            HttpListenerContext context = await _listener.GetContextAsync().WaitAsync(TimeSpan.FromSeconds(10));
            return (await context.AcceptWebSocketAsync(null)).WebSocket;
        }

        public void Dispose() => _listener.Close();
    }
}
