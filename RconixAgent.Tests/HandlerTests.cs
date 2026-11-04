using System.Text;
using RconixAgent.Config;
using RconixAgent.Handlers;
using RconixAgent.Protocol;
using RconixAgent.Protocol.Models;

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

    [Theory]
    [InlineData("Xv8q-2LmT-r9Wd-Kp4z")]
    [InlineData("")]
    public async Task SetRconPasswordWritesThePasswordAndAnswersWithTheRequestMessageId(string password)
    {
        FakeRconPassword rconPassword = new("old-password");
        using AgentConnection agent = await AgentConnection.OpenAsync(
            new AgentConfig { RconServerManagementEnabled = true }, rconPassword: rconPassword);

        await agent.SendAsync(SetRconPassword(-7, $$"""{"password":"{{password}}"}"""));

        AgentMessage response = await agent.ReceiveAsync();
        Assert.Equal(-7, response.MessageId);
        Assert.Equal(MessageType.SetRconPassword, response.Type);
        Assert.Equal("""{"success":true}""", response.GetPayloadAsString());
        Assert.Equal(password, rconPassword.Password);
    }

    [Fact]
    public async Task SetRconPasswordIsRefusedWhileManagementIsDisabled()
    {
        FakeRconPassword rconPassword = new("old-password");
        using AgentConnection agent = await AgentConnection.OpenAsync(
            new AgentConfig { RconServerManagementEnabled = false }, rconPassword: rconPassword);

        await agent.SendAsync(SetRconPassword(-8, """{"password":"Xv8q-2LmT-r9Wd-Kp4z"}"""));

        SetRconPasswordResponse? response = (await agent.ReceiveAsync()).GetPayloadAsJson<SetRconPasswordResponse>();
        Assert.NotNull(response);
        Assert.False(response.Success);
        Assert.Equal(RconCommandHandler.ManagementDisabledError, response.Error);
        Assert.Equal(0, rconPassword.Writes);
    }

    [Theory]
    [InlineData("""{"password":"with space"}""")]
    [InlineData("""{"password":"with\"quote"}""")]
    [InlineData("""{"password":"semi;colon"}""")]
    [InlineData("""{"password":"кириллица"}""")]
    [InlineData("""{"password":null}""")]
    [InlineData("not json")]
    public async Task SetRconPasswordRejectsPasswordsThatCannotBeWrittenSafely(string payload)
    {
        FakeRconPassword rconPassword = new("old-password");
        using AgentConnection agent = await AgentConnection.OpenAsync(
            new AgentConfig { RconServerManagementEnabled = true }, rconPassword: rconPassword);

        await agent.SendAsync(SetRconPassword(-9, payload));

        SetRconPasswordResponse? response = (await agent.ReceiveAsync()).GetPayloadAsJson<SetRconPasswordResponse>();
        Assert.NotNull(response);
        Assert.False(response.Success);
        Assert.Equal(RconCommandHandler.InvalidPasswordError, response.Error);
        Assert.Equal("old-password", rconPassword.Password);
    }

    [Fact]
    public void PasswordsLongerThan64CharactersAreRejected()
    {
        Assert.True(RconCommandHandler.IsValidPassword(new string('x', 64)));
        Assert.False(RconCommandHandler.IsValidPassword(new string('x', 65)));
    }

    private static AgentMessage SetRconPassword(short messageId, string payload) =>
        new(messageId, MessageType.SetRconPassword, Encoding.UTF8.GetBytes(payload));
}
