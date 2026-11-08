using RconixAgent.Protocol;

namespace RconixAgent.Services;

/// <summary>
/// Sends agent-initiated requests to the agent server and waits for their responses.
/// </summary>
public interface IAgentRequestSender
{
    /// <summary>
    /// Sends a request with a JSON payload on the current registered connection and returns the server's response,
    /// which keeps the request's message ID and type. May be called from any thread; never blocks.
    /// </summary>
    /// <exception cref="AgentNotConnectedException">The agent is not registered with the server, or the connection
    /// was lost before the response arrived.</exception>
    /// <exception cref="TimeoutException">No response arrived within the timeout.</exception>
    Task<AgentMessage> RequestAsync<T>(MessageType type, T payload, TimeSpan timeout,
        CancellationToken cancellationToken = default);
}
