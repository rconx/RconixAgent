using RconixAgent.Protocol;
using RconixAgent.Services;

namespace RconixAgent.Tests.Support;

/// <summary>
/// Records the requests sent to the agent server and answers each with the configured response.
/// </summary>
internal sealed class FakeRequestSender : IAgentRequestSender
{
    private object? _response;
    private MessageType? _responseType;
    private Exception? _failure;
    private Action? _beforeResponding;

    public List<(MessageType Type, object Payload)> Sent { get; } = [];

    public void Respond(object response, Action? beforeResponding = null, MessageType? type = null)
    {
        _response = response;
        _responseType = type;
        _beforeResponding = beforeResponding;
    }

    public void Fail(Exception failure) => _failure = failure;

    public Task<AgentMessage> RequestAsync<T>(MessageType type, T payload, TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        lock (Sent)
        {
            Sent.Add((type, payload!));
        }

        if (_failure != null)
        {
            return Task.FromException<AgentMessage>(_failure);
        }

        _beforeResponding?.Invoke();
        return Task.FromResult(AgentMessage.CreateJson<object>(1, _responseType ?? type, _response!));
    }
}
