using System.Net;
using System.Net.Sockets;

namespace RconixAgent.Tests.Support;

/// <summary>
/// Relays TCP connections to a local server until it is frozen: the connections open by then stay open but carry
/// nothing in either direction any more, as when the network between the agent and the server fails without closing
/// them. Connections opened afterwards are relayed again.
/// </summary>
internal sealed class FreezableProxy : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly int _targetPort;
    private readonly CancellationTokenSource _disposed = new();
    private readonly Lock _lock = new();
    private readonly List<TcpClient> _clients = [];
    private CancellationTokenSource _relaying = new();

    /// <param name="targetUrl">The URL of the server to relay to, such as <see cref="AgentServer.Url"/>.</param>
    public FreezableProxy(string targetUrl)
    {
        Uri target = new(targetUrl);
        _targetPort = target.Port;
        _listener.Start();
        Url = new UriBuilder(target) { Port = ((IPEndPoint)_listener.LocalEndpoint).Port }.Uri.ToString();
        _ = AcceptLoopAsync();
    }

    /// <summary>
    /// The URL of the server through the proxy.
    /// </summary>
    public string Url { get; }

    /// <summary>
    /// Stops relaying the connections that are open, without closing them.
    /// </summary>
    public void Freeze()
    {
        lock (_lock)
        {
            _relaying.Cancel();
            _relaying = new CancellationTokenSource();
        }
    }

    private async Task AcceptLoopAsync()
    {
        try
        {
            while (true)
            {
                TcpClient agent = await _listener.AcceptTcpClientAsync(_disposed.Token);
                TcpClient server = new();
                CancellationToken relaying;
                lock (_lock)
                {
                    _clients.Add(agent);
                    _clients.Add(server);
                    relaying = _relaying.Token;
                }

                await server.ConnectAsync(IPAddress.Loopback, _targetPort, _disposed.Token);
                _ = RelayAsync(agent.GetStream(), server.GetStream(), relaying);
                _ = RelayAsync(server.GetStream(), agent.GetStream(), relaying);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException)
        {
            // The proxy was disposed
        }
    }

    private static async Task RelayAsync(NetworkStream from, NetworkStream to, CancellationToken relaying)
    {
        byte[] buffer = new byte[8192];
        try
        {
            while (true)
            {
                int read = await from.ReadAsync(buffer, relaying);
                if (read == 0)
                {
                    // Closed by one side, so closed for the other
                    to.Socket.Shutdown(SocketShutdown.Send);
                    return;
                }
                await to.WriteAsync(buffer.AsMemory(0, read), relaying);
            }
        }
        catch (OperationCanceledException)
        {
            // Frozen, which leaves both sides open
        }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException)
        {
            // Dropped by one side, so dropped for the other
            to.Close();
        }
    }

    public void Dispose()
    {
        _disposed.Cancel();
        _listener.Stop();
        lock (_lock)
        {
            foreach (TcpClient client in _clients)
            {
                client.Dispose();
            }
            _clients.Clear();
        }
    }
}
