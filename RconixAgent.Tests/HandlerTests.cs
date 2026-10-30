using RconixAgent.Config;
using RconixAgent.Protocol;
using RconixAgent.Services;

namespace RconixAgent.Tests;

public sealed class HandlerTests
{
    [Theory]
    [InlineData(5)] // ConsoleLog
    [InlineData(6)] // ExecCommand
    [InlineData(7)] // ListFiles
    [InlineData(8)] // ReadFile
    [InlineData(9)] // ReadFileError
    [InlineData(10)] // SendConsoleLogs
    public async Task RetiredCommandsAreConfirmedAndIgnoredAndConnectionRemainsUsable(byte typeCode)
    {
        Assert.False(Enum.IsDefined((MessageType)typeCode));
        using AgentConnection agent = await AgentConnection.OpenAsync(new AgentConfig());
        // Invalid JSON must also be ignored: retired commands have no payload handler.
        await agent.SendAsync(new AgentMessage(short.MinValue, typeCode, [0xFF]));
        await AssertOkAsync(agent, short.MinValue);
        await agent.CloseAsync();
    }

    [Fact]
    public async Task ServerMessageResentAfterALostOkIsConfirmedAgain()
    {
        using AgentConnection agent = await AgentConnection.OpenAsync(new AgentConfig());
        await agent.SendAsync(new AgentMessage(-1, 10, [0xFF]));
        await AssertOkAsync(agent, -1);
        await agent.SendAsync(new AgentMessage(-1, 10, [0xFF]));
        await AssertOkAsync(agent, -1);
        await agent.CloseAsync();
    }

    [Fact]
    public async Task UnconfirmedAgentMessageIsResentWithTheSameIdUntilTheServerConfirmsIt()
    {
        using AgentConnection agent = await AgentConnection.OpenAsync(new AgentConfig());
        agent.Client.Send(MessageType.PlayerChat, new { Message = "first" });
        AgentMessage sent = await agent.ReceiveAsync();
        AgentMessage resent = await agent.ReceiveAsync();
        Assert.Equal(MessageType.PlayerChat, resent.Type);
        Assert.Equal(sent.MessageId, resent.MessageId);
        Assert.Equal(sent.Payload, resent.Payload);

        await agent.SendAsync(new AgentMessage(sent.MessageId, MessageType.Ok));
        // Past the second retry, which would have been sent OkTimeout(1) after the first one.
        await Task.Delay(AgentWebSocketClient.OkTimeout(1) + TimeSpan.FromMilliseconds(500));
        agent.Client.Send(MessageType.PlayerChat, new { Message = "second" });

        AgentMessage next = await agent.ReceiveAsync();
        Assert.NotEqual(sent.MessageId, next.MessageId);
        Assert.Contains("second", next.GetPayloadAsString(), StringComparison.Ordinal);
        await agent.SendAsync(new AgentMessage(next.MessageId, MessageType.Ok));
        await agent.CloseAsync();
    }

    private static async Task AssertOkAsync(AgentConnection agent, short messageId)
    {
        AgentMessage ok = await agent.ReceiveAsync();
        Assert.Equal(MessageType.Ok, ok.Type);
        Assert.Equal(messageId, ok.MessageId);
        Assert.Empty(ok.Payload);
    }
}
