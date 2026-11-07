using System.Collections.Concurrent;
using RconixAgent.Protocol;
using RconixAgent.Services;

namespace RconixAgent.Tests.Support;

/// <summary>
/// A connection that records the messages sent on it, and can be lost by a test.
/// </summary>
internal sealed class TestConnection : IAgentConnection
{
    private volatile bool _isActive = true;

    public ConcurrentQueue<AgentMessage> Sent { get; } = new();

    public bool IsActive => _isActive;

    public void Lose() => _isActive = false;

    public void Send(AgentMessage message)
    {
        if (_isActive)
        {
            Sent.Enqueue(message);
        }
    }
}
