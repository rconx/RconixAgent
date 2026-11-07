using System.Net.WebSockets;
using RconixAgent.Protocol;

namespace RconixAgent.Services;

/// <summary>
/// One WebSocket connection to the agent server, from the completed handshake until it is lost or closed. Everything
/// started for the connection (CONNECT payload collection, the CONNECT response timeout, queued messages, responses
/// to its requests) observes <see cref="Token"/>, which is cancelled when the connection ends, so none of it can reach a
/// later connection.
/// </summary>
internal sealed class AgentConnection : IAgentConnection, IDisposable
{
    private const int RegistrationPending = 0;
    private const int RegistrationAccepted = 1;
    private const int RegistrationExpired = 2;
    private const int NoConnectMessage = int.MinValue;

    private readonly AgentWebSocketClient _client;
    private readonly CancellationTokenSource _cts;
    private readonly TaskCompletionSource _registered = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _registrationState;
    // ID of the one CONNECT message sent on this connection; only a response to it is accepted
    private int _connectMessageId = NoConnectMessage;

    public AgentConnection(AgentWebSocketClient client, ClientWebSocket socket, CancellationToken lifetimeToken)
    {
        _client = client;
        Socket = socket;
        _cts = CancellationTokenSource.CreateLinkedTokenSource(lifetimeToken);
        // Cached so that work still running can observe the cancellation once the source has been disposed
        Token = _cts.Token;
    }

    public ClientWebSocket Socket { get; }

    /// <summary>
    /// Cancelled once the connection has ended, or the client is disposed.
    /// </summary>
    public CancellationToken Token { get; }

    public bool IsActive => !Token.IsCancellationRequested;

    /// <summary>
    /// True once the server has accepted a CONNECT message sent on this connection.
    /// </summary>
    public bool IsRegistered => Volatile.Read(ref _registrationState) == RegistrationAccepted;

    /// <summary>
    /// Completes once the connection is registered.
    /// </summary>
    public Task Registered => _registered.Task;

    public void SetConnectMessageId(short messageId) => Volatile.Write(ref _connectMessageId, messageId);

    public bool IsConnectResponse(AgentMessage message) => message.MessageId == Volatile.Read(ref _connectMessageId);

    /// <summary>
    /// Registers the connection, unless its registration has already expired.
    /// </summary>
    public bool TryAcceptRegistration()
    {
        if (Interlocked.CompareExchange(ref _registrationState, RegistrationAccepted, RegistrationPending) != RegistrationPending)
        {
            return false;
        }

        _registered.TrySetResult();
        return true;
    }

    /// <summary>
    /// Expires the registration, unless the connection has already been registered.
    /// </summary>
    public bool TryExpireRegistration() =>
        Interlocked.CompareExchange(ref _registrationState, RegistrationExpired, RegistrationPending) == RegistrationPending;

    public void Send(AgentMessage message) => _ = SendAsync(message, CancellationToken.None);

    /// <summary>
    /// Queues a message on this connection; see <see cref="AgentWebSocketClient.SendAsync(AgentMessage, CancellationToken)"/>.
    /// </summary>
    public Task SendAsync(AgentMessage message, CancellationToken cancellationToken = default) =>
        _client.Enqueue(this, message.Type, () => message, cancellationToken);

    /// <summary>
    /// Queues an agent-initiated message on this connection; it is numbered and serialized when it is sent.
    /// </summary>
    public Task SendAsync<T>(MessageType type, T payload, CancellationToken cancellationToken = default) =>
        _client.Enqueue(this, type, () => AgentMessage.CreateJson(_client.NextMessageId(), type, payload), cancellationToken);

    /// <summary>
    /// Ends the connection: cancels its work and aborts the socket, which makes the receiving loop return, so that
    /// the client reconnects. Safe to call from any thread, more than once.
    /// </summary>
    public void Terminate()
    {
        try
        {
            _cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Already ended, which cancelled the token
        }

        Socket.Abort();
    }

    public void Dispose()
    {
        Terminate();
        Socket.Dispose();
        _cts.Dispose();
    }
}
