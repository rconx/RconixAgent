using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using RconixAgent.Config;
using RconixAgent.Handlers;
using RconixAgent.Protocol;
using RconixAgent.Protocol.Models;
using RconixAgent.Services;

namespace RconixAgent.Tests;

internal sealed class AgentConnection : IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly AgentWebSocketClient _client;
    private readonly ConsoleLogService _logs;
    private WebSocket? _socket;
    private TcpClient? _acceptedClient;
    private short _messageId;

    private AgentConnection(AgentConfig config, string root)
    {
        _listener.Start();
        config.ServerUrl = $"ws://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}/";
        _client = new AgentWebSocketClient(config,
            () => Task.FromResult(new ConnectPayload { AuthToken = "test", AgentVersion = "test" }), NullLogger.Instance);
        _logs = new ConsoleLogService(config, NullLogger.Instance, TimeProvider.System,
            (payload, token) => _client.SendBinaryAsync(MessageType.ConsoleLog, payload, token));
        _client.Start(new MessageDispatcher(null!, new FileCommandHandler(null!, config, _client, root),
            new ConsoleLogsHandler(_logs), NullLogger.Instance));
    }

    public static async Task<AgentConnection> OpenAsync(AgentConfig config, string root)
    {
        AgentConnection connection = new(config, root);
        try
        {
            TcpClient tcp = await connection._listener.AcceptTcpClientAsync().WaitAsync(Timeout);
            connection._acceptedClient = tcp;
            NetworkStream stream = tcp.GetStream();
            string? key = null;
            using (StreamReader reader = new(stream, Encoding.ASCII, leaveOpen: true))
            {
                string? line;
                while (!string.IsNullOrEmpty(line = await reader.ReadLineAsync().WaitAsync(Timeout)))
                {
                    if (line.StartsWith("Sec-WebSocket-Key:", StringComparison.OrdinalIgnoreCase))
                    {
                        key = line.Split(':', 2)[1].Trim();
                    }
                }
            }
            Assert.NotNull(key);
            // RFC 6455 requires SHA-1 here for the WebSocket upgrade, not for authentication.
            string accept = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(
                key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
            byte[] response = Encoding.ASCII.GetBytes("HTTP/1.1 101 Switching Protocols\r\n" +
                "Upgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: " + accept + "\r\n\r\n");
            await stream.WriteAsync(response);
            connection._socket = WebSocket.CreateFromStream(stream, isServer: true, subProtocol: null,
                keepAliveInterval: TimeSpan.FromMinutes(1));
            AgentMessage connect = await connection.ReceiveAsync();
            Assert.Equal(MessageType.Connect, connect.Type);
            await connection.SendAsync(AgentMessage.CreateJson(connect.MessageId, MessageType.Connect,
                new ConnectResponse { Success = true }));
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    public async Task<AgentMessage> RequestAsync<T>(MessageType type, T payload)
    {
        await SendAsync(AgentMessage.CreateJson(--_messageId, type, payload));
        AgentMessage response = await ReceiveAsync();
        Assert.Equal(_messageId, response.MessageId);
        return response;
    }

    public async Task SendAsync(AgentMessage message)
    {
        using CancellationTokenSource timeout = new(Timeout);
        await _socket!.SendAsync(message.ToBytes(), WebSocketMessageType.Binary, true, timeout.Token);
    }

    public async Task<AgentMessage> ReceiveAsync()
    {
        using CancellationTokenSource timeout = new(Timeout);
        using MemoryStream bytes = new();
        byte[] buffer = new byte[8192];
        WebSocketReceiveResult result;
        do
        {
            result = await _socket!.ReceiveAsync(new ArraySegment<byte>(buffer), timeout.Token);
            Assert.Equal(WebSocketMessageType.Binary, result.MessageType);
            bytes.Write(buffer, 0, result.Count);
        } while (!result.EndOfMessage);
        return AgentMessage.FromBytes(bytes.ToArray());
    }

    public void Capture(string text) => _logs.EnqueueLog(text);

    public void Dispose()
    {
        _logs.Dispose();
        _client.Dispose();
        _socket?.Abort();
        _socket?.Dispose();
        _acceptedClient?.Dispose();
        _listener.Stop();
    }
}
