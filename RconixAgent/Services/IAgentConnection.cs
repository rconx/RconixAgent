using RconixAgent.Protocol;

namespace RconixAgent.Services;

/// <summary>
/// The connection a server message was received on. Work it requests, such as a game action posted to the main game
/// thread or a response, belongs to this connection: it is dropped once the connection has been lost, and never sent
/// on a later connection.
/// </summary>
public interface IAgentConnection
{
    /// <summary>
    /// True until the connection is lost or closed; it never becomes true again.
    /// </summary>
    bool IsActive { get; }

    /// <summary>
    /// Queues a message, such as a response that keeps the message ID of its request, on this connection only.
    /// The message is dropped if the connection is no longer active. Never blocks and never throws.
    /// </summary>
    void Send(AgentMessage message);
}
