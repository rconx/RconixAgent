using System.Threading.Tasks;
using RconixAgent.Protocol;

namespace RconixAgent.Handlers;

/// <summary>
/// Interface for handlers processing incoming server messages.
/// </summary>
public interface IIncomingMessageHandler
{
    bool CanHandle(MessageType type);
    Task<AgentMessage?> HandleAsync(AgentMessage message);
}
