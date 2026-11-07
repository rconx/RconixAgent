namespace RconixAgent.Services;

/// <summary>
/// Thrown when a request cannot be answered because the agent is not connected to the agent server.
/// </summary>
public sealed class AgentNotConnectedException : Exception
{
    public AgentNotConnectedException()
    {
    }

    public AgentNotConnectedException(string message) : base(message)
    {
    }

    public AgentNotConnectedException(string message, Exception innerException) : base(message, innerException)
    {
    }
}
