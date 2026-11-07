using Microsoft.Extensions.Logging.Abstractions;
using RconixAgent.Config;
using RconixAgent.Protocol;
using RconixAgent.Protocol.Models;
using RconixAgent.Services;

namespace RconixAgent.Tests.Support;

/// <summary>
/// An agent client registered with a local agent server, for tests of the messages the agent sends.
/// </summary>
internal sealed class RegisteredClient : IDisposable
{
    private const byte MarkerTypeCode = 255;

    private readonly AgentServer _server;

    private RegisteredClient(AgentServer server, AgentWebSocketClient client, ServerConnection connection)
    {
        _server = server;
        Client = client;
        Connection = connection;
    }

    public AgentWebSocketClient Client { get; }

    public ServerConnection Connection { get; }

    public static async Task<RegisteredClient> StartAsync()
    {
        AgentServer server = new();
        AgentWebSocketClient client = new(new AgentConfig { ServerUrl = server.Url },
            _ => Task.FromResult(new ConnectPayload { AuthToken = "token", AgentVersion = "1.0.0" }), NullLogger.Instance);
        EventRecorder registered = new();
        client.Registered += registered.Handler;
        client.Start((_, _) => { });

        ServerConnection connection = await server.AcceptRegisteredAsync();
        await registered.NextAsync();
        return new RegisteredClient(server, client, connection);
    }

    /// <summary>
    /// Fails if the agent has sent a message that the server has not received yet: the agent sends messages in order,
    /// so a marker it sends now must be the next message to arrive.
    /// </summary>
    public async Task AssertNothingSentAsync()
    {
        Client.Send(new AgentMessage(short.MinValue, MarkerTypeCode));
        AgentMessage next = await Connection.ReceiveAsync();
        Assert.True(next.TypeCode == MarkerTypeCode, $"The agent sent {next.Type}");
    }

    public void Dispose()
    {
        Client.Dispose();
        Connection.Dispose();
        _server.Dispose();
    }
}
