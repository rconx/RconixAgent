using RconixAgent.Config;
using RconixAgent.Protocol;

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
    public async Task RetiredCommandsAreIgnoredAndConnectionRemainsUsable(byte typeCode)
    {
        Assert.False(Enum.IsDefined((MessageType)typeCode));
        using AgentConnection agent = await AgentConnection.OpenAsync(new AgentConfig());
        // Invalid JSON must also be ignored: retired commands have no payload handler.
        await agent.SendAsync(new AgentMessage(short.MinValue, typeCode, [0xFF]));
        await agent.CloseAsync();
    }
}
