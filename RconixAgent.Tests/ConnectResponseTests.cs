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
    [InlineData(ConnectErrorType.Generic, "GENERIC")]
    [InlineData(ConnectErrorType.Redirect, "REDIRECT")]
    [InlineData(ConnectErrorType.AlreadyAuthenticated, "ALREADY_AUTHENTICATED")]
    [InlineData(ConnectErrorType.InvalidToken, "INVALID_TOKEN")]
    public void ErrorTypeUsesProtocolNames(string errorType, string wireName)
    {
        ConnectResponse response = new() { ErrorType = errorType };
        string json = JsonSerializer.Serialize(response);
        using JsonDocument document = JsonDocument.Parse(json);
        Assert.Equal(wireName, document.RootElement.GetProperty("error_type").GetString());
        Assert.Equal(errorType, JsonSerializer.Deserialize<ConnectResponse>(json)!.ErrorType);
    }

    [Fact]
    public void MissingErrorTypeIsTreatedAsTransient()
    {
        ConnectResponse? response = JsonSerializer.Deserialize<ConnectResponse>("""{"success":false,"error":"Invalid authentication token"}""");
        Assert.Null(response!.ErrorType);
        using AgentWebSocketClient client = CreateClient(new AgentConfig());
        Assert.False(Handle(client, response));
        Assert.False(Lifetime(client).IsCancellationRequested);
    }

    [Theory]
    [InlineData("wss://fra.agent.rconix.gg/cs2/cssharp", true)]
    [InlineData("ws://fra.agent.rconix.gg/cs2/cssharp", true)]
    [InlineData("wss://", false)]
    [InlineData("", false)]
    [InlineData("not a URL", false)]
    [InlineData(null, false)]
    public void RedirectIsParsedAndNeverCancelsLifetime(string? redirect, bool accepted)
    {
        AgentConfig config = new() { ServerUrl = "wss://bootstrap.agent.rconix.gg/cs2/cssharp" };
        using AgentWebSocketClient client = CreateClient(config);
        bool reconnectImmediately = Handle(client, new ConnectResponse
        {
            ErrorType = ConnectErrorType.Redirect,
            RedirectUrl = redirect,
            Error = "Invalid authentication token"
        });

        Assert.Equal(accepted, reconnectImmediately);
        Assert.False(Lifetime(client).IsCancellationRequested);
        Assert.False(client.IsRegistered);
        Assert.Equal(accepted ? new Uri(redirect!) : null, Field<Uri?>(client, "_redirectUri"));
        Assert.Equal("wss://bootstrap.agent.rconix.gg/cs2/cssharp", config.ServerUrl);
    }

    [Theory]
    [InlineData(ConnectErrorType.InvalidToken, "arbitrary diagnostic text", true)]
    [InlineData(ConnectErrorType.InvalidToken, null, true)]
    [InlineData(ConnectErrorType.AlreadyAuthenticated, "changed backend wording", true)]
    [InlineData(ConnectErrorType.AlreadyAuthenticated, null, true)]
    [InlineData(ConnectErrorType.Generic, "Invalid authentication token", false)]
    [InlineData(ConnectErrorType.Generic, "Internal server error", false)]
    [InlineData(ConnectErrorType.Generic, null, false)]
    public void OnlyAuthenticationErrorTypesCancelLifetime(string errorType, string? error, bool permanent)
    {
        using AgentWebSocketClient client = CreateClient(new AgentConfig());
        Assert.False(Handle(client, new ConnectResponse { ErrorType = errorType, Error = error }));
        Assert.Equal(permanent, Lifetime(client).IsCancellationRequested);
        Assert.False(client.IsRegistered);
    }

    [Fact]
    public void UnknownErrorTypeIsTreatedAsTransient()
    {
        ConnectResponse? response = JsonSerializer.Deserialize<ConnectResponse>("""{"success":false,"error_type":"RATE_LIMITED","new_field":{"nested":[1,2]}}""");
        Assert.Equal("RATE_LIMITED", response!.ErrorType);
        using AgentWebSocketClient client = CreateClient(new AgentConfig());
        Assert.False(Handle(client, response));
        Assert.False(Lifetime(client).IsCancellationRequested);
        Assert.False(client.IsRegistered);
    }

    [Fact]
    public void SuccessWithUnknownErrorTypeRegisters()
    {
        using AgentWebSocketClient client = CreateClient(new AgentConfig());
        Handle(client, new ConnectResponse { Success = true, ErrorType = "SOMETHING_NEW" });
        Assert.True(client.IsRegistered);
    }

    [Fact]
    public void InvalidRedirectKeepsTheSelectedRegion()
    {
        using AgentWebSocketClient client = CreateClient(new AgentConfig());
        Handle(client, new ConnectResponse { ErrorType = ConnectErrorType.Redirect, RedirectUrl = "wss://regional.example/cs2/cssharp" });
        Assert.False(Handle(client, new ConnectResponse { ErrorType = ConnectErrorType.Redirect, RedirectUrl = "not a URL" }));
        Assert.Equal(new Uri("wss://regional.example/cs2/cssharp"), Field<Uri?>(client, "_redirectUri"));
        Assert.False(Lifetime(client).IsCancellationRequested);
    }

    [Fact]
    public void GenericErrorDoesNotRedirectEvenWhenUrlIsPresent()
    {
        using AgentWebSocketClient client = CreateClient(new AgentConfig());
        Assert.False(Handle(client, new ConnectResponse { ErrorType = ConnectErrorType.Generic, RedirectUrl = "wss://regional.example/cs2/cssharp" }));
        Assert.Null(Field<Uri?>(client, "_redirectUri"));
    }

    [Fact]
    public void SuccessRegistersOnceAndIgnoresLateResponses()
    {
        using AgentWebSocketClient client = CreateClient(new AgentConfig());
        int registrations = 0;
        client.Registered += (_, _) => registrations++;
        Handle(client, new ConnectResponse { Success = true });
        Handle(client, new ConnectResponse { ErrorType = ConnectErrorType.InvalidToken });
        Assert.True(client.IsRegistered);
        Assert.Equal(1, registrations);
        Assert.False(Lifetime(client).IsCancellationRequested);
    }

    [Fact]
    public async Task RedirectReconnectsAndKeepsRegionalEndpointAfterDisconnect()
    {
        using TestServer bootstrap = new TestServer();
        using TestServer regional = new TestServer();
        AgentConfig config = new AgentConfig { ServerUrl = bootstrap.Url, ReconnectDelaySeconds = 60 };
        using AgentWebSocketClient client = CreateClient(config);
        TaskCompletionSource registered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        client.Registered += (_, _) => registered.TrySetResult();
        client.Start(null!);

        using (WebSocket first = await bootstrap.AcceptAsync())
        {
            await ReadConnectAsync(first);
            await ReplyAsync(first, new ConnectResponse { ErrorType = ConnectErrorType.Redirect, RedirectUrl = regional.Url });
            // No close frame: the agent must leave the old socket on its own.
            using WebSocket second = await regional.AcceptAsync();
            await ReadConnectAsync(second);
            await ReplyAsync(second, new ConnectResponse { Success = true });
            await registered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.True(client.IsRegistered);
            // Normal disconnects still use the configured retry delay.
            config.ReconnectDelaySeconds = 1;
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
        _ => Task.FromResult(new ConnectPayload { AuthToken = "test-token", AgentVersion = "test" }),
        NullLogger.Instance);

    private static bool Handle(AgentWebSocketClient client, ConnectResponse response) =>
        (bool)typeof(AgentWebSocketClient).GetMethod("HandleConnectResponse", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(client, [AgentMessage.CreateJson(1, MessageType.Connect, response)])!;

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
