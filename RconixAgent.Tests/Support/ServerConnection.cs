using System.Net;
using System.Net.WebSockets;
using System.Threading.Channels;
using RconixAgent.Protocol;

namespace RconixAgent.Tests.Support;

/// <summary>
/// The server side of a connection opened by the agent. Messages from the agent are received in the background,
/// so that a test can also tell whether the agent sent nothing or closed the connection.
/// </summary>
internal sealed class ServerConnection : IDisposable
{
    private readonly HttpListenerContext _context;
    private readonly WebSocket _socket;
    private readonly Channel<AgentMessage> _messages = Channel.CreateUnbounded<AgentMessage>();
    private readonly Task _receiving;

    public ServerConnection(HttpListenerContext context, WebSocket socket)
    {
        _context = context;
        _socket = socket;
        _receiving = ReceiveLoopAsync();
    }

    public WebSocketState State => _socket.State;

    /// <summary>
    /// The status the agent closed the connection with, once it has.
    /// </summary>
    public WebSocketCloseStatus? CloseStatus => _socket.CloseStatus;

    /// <summary>
    /// Completes once the agent has closed or dropped the connection.
    /// </summary>
    public Task Closed => _receiving.WaitAsync(AgentServer.Timeout);

    public async Task<AgentMessage> ReceiveAsync() =>
        await _messages.Reader.ReadAsync().AsTask().WaitAsync(AgentServer.Timeout);

    public async Task<AgentMessage> ReceiveAsync(MessageType expectedType)
    {
        AgentMessage message = await ReceiveAsync();
        Assert.Equal(expectedType, message.Type);
        return message;
    }

    /// <summary>
    /// Fails if the agent sends a message within the given time.
    /// </summary>
    public async Task AssertNoMessageAsync(TimeSpan duration)
    {
        await Task.Delay(duration);
        Assert.False(_messages.Reader.TryRead(out AgentMessage? message), $"The agent sent {message?.Type}");
    }

    public Task SendAsync(AgentMessage message) => SendRawAsync(message.ToBytes());

    /// <summary>
    /// Answers a request with the same message ID and type, as the protocol requires.
    /// </summary>
    public Task RespondAsync<T>(AgentMessage request, T payload) =>
        SendAsync(AgentMessage.CreateJson(request.MessageId, request.Type, payload));

    public async Task SendRawAsync(byte[] bytes, bool endOfMessage = true,
        WebSocketMessageType messageType = WebSocketMessageType.Binary)
    {
        using CancellationTokenSource timeout = new(AgentServer.Timeout);
        await _socket.SendAsync(bytes, messageType, endOfMessage, timeout.Token);
    }

    /// <summary>
    /// Starts the close handshake; the agent completes it by closing its side as well.
    /// </summary>
    public async Task CloseAsync(WebSocketCloseStatus status = WebSocketCloseStatus.NormalClosure)
    {
        using CancellationTokenSource timeout = new(AgentServer.Timeout);
        await _socket.CloseOutputAsync(status, "Closed by the test", timeout.Token);
        await Closed;
    }

    /// <summary>
    /// Drops the connection without a close handshake, as a crashed server or a network failure would.
    /// </summary>
    public void Abort()
    {
        _socket.Abort();
        // Aborting the WebSocket alone keeps the HTTP connection open
        _context.Response.Abort();
    }

    private async Task ReceiveLoopAsync()
    {
        byte[] buffer = new byte[8192];
        using MemoryStream message = new();
        try
        {
            while (true)
            {
                WebSocketReceiveResult result = await _socket.ReceiveAsync(new ArraySegment<byte>(buffer), CancellationToken.None);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    return;
                }

                message.Write(buffer, 0, result.Count);
                if (result.EndOfMessage)
                {
                    _messages.Writer.TryWrite(AgentMessage.FromBytes(message.ToArray()));
                    message.SetLength(0);
                }
            }
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or ObjectDisposedException)
        {
            // The connection was dropped
        }
        finally
        {
            _messages.Writer.TryComplete();
        }
    }

    public void Dispose()
    {
        Abort();
        _socket.Dispose();
    }
}
