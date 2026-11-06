using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Threading.Channels;
using RconixAgent.Protocol;
using RconixAgent.Protocol.Models;

namespace RconixAgent.Tests.Support;

/// <summary>
/// Plays the agent server on a local port: accepts the agent's WebSocket connections, so that tests can exchange
/// protocol messages over them.
/// </summary>
internal sealed class AgentServer : IDisposable
{
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private readonly HttpListener _listener = new();
    private readonly Channel<ServerConnection> _connections = Channel.CreateUnbounded<ServerConnection>();

    public string Url { get; }

    public AgentServer()
    {
        using TcpListener portReservation = new(IPAddress.Loopback, 0);
        portReservation.Start();
        int port = ((IPEndPoint)portReservation.LocalEndpoint).Port;
        portReservation.Stop();

        _listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        _listener.Start();
        Url = $"ws://127.0.0.1:{port}/cs2/cssharp";
        _ = AcceptLoopAsync();
    }

    /// <summary>
    /// Returns the next connection the agent opens.
    /// </summary>
    public async Task<ServerConnection> AcceptAsync() =>
        await _connections.Reader.ReadAsync().AsTask().WaitAsync(Timeout);

    /// <summary>
    /// Returns the next connection the agent opens, once its CONNECT message has been answered with success.
    /// </summary>
    public async Task<ServerConnection> AcceptRegisteredAsync()
    {
        ServerConnection connection = await AcceptAsync();
        AgentMessage connect = await connection.ReceiveAsync(MessageType.Connect);
        await connection.RespondAsync(connect, new ConnectResponse { Success = true, Message = "Welcome" });
        return connection;
    }

    /// <summary>
    /// Fails if the agent opens a connection within the given time.
    /// </summary>
    public async Task AssertNoConnectionAsync(TimeSpan duration)
    {
        await Task.Delay(duration);
        Assert.False(_connections.Reader.TryRead(out ServerConnection? connection), "The agent opened a connection");
        connection?.Dispose();
    }

    private async Task AcceptLoopAsync()
    {
        while (_listener.IsListening)
        {
            try
            {
                HttpListenerContext context = await _listener.GetContextAsync();
                HttpListenerWebSocketContext webSocketContext = await context.AcceptWebSocketAsync(subProtocol: null);
                _connections.Writer.TryWrite(new ServerConnection(context, webSocketContext.WebSocket));
            }
            catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException or WebSocketException)
            {
                // The listener was stopped, or the agent dropped the connection during the handshake
            }
        }
    }

    public void Dispose()
    {
        _listener.Close();
        while (_connections.Reader.TryRead(out ServerConnection? connection))
        {
            connection.Dispose();
        }
    }
}
