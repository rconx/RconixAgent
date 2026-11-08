using System.Text;
using System.Text.Json;
using RconixAgent.Protocol;
using RconixAgent.Protocol.Models;

namespace RconixAgent.Tests.Protocol;

public sealed class AgentMessageTests
{
    [Fact]
    public void BytesAreTheBigEndianIdTheTypeCodeAndThePayload()
    {
        AgentMessage message = new(0x1234, MessageType.KickPlayer, [0xAA, 0xBB]);

        Assert.Equal([0x12, 0x34, 12, 0xAA, 0xBB], message.ToBytes());
    }

    [Fact]
    public void MessageWithoutPayloadIsOnlyTheHeader()
    {
        AgentMessage message = new(-2, MessageType.Report);

        Assert.Empty(message.Payload);
        Assert.Equal([0xFF, 0xFE, 2], message.ToBytes());
    }

    [Theory]
    [InlineData(short.MinValue)]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(short.MaxValue)]
    public void MessageSurvivesARoundTrip(short messageId)
    {
        AgentMessage restored = AgentMessage.FromBytes(new AgentMessage(messageId, MessageType.Connect, [1, 2, 3]).ToBytes());

        Assert.Equal(messageId, restored.MessageId);
        Assert.Equal(MessageType.Connect, restored.Type);
        Assert.Equal([1, 2, 3], restored.Payload);
    }

    [Fact]
    public void UnknownTypeCodeIsKept()
    {
        AgentMessage restored = AgentMessage.FromBytes([0x00, 0x07, 200]);

        Assert.Equal(7, restored.MessageId);
        Assert.Equal(200, restored.TypeCode);
        Assert.False(Enum.IsDefined(restored.Type));
        Assert.Empty(restored.Payload);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void DataShorterThanTheHeaderIsRejected(int length)
    {
        Assert.Throws<ArgumentException>(() => AgentMessage.FromBytes(new byte[length]));
    }

    [Fact]
    public void ParsedPayloadIsACopyOfTheData()
    {
        byte[] data = [0x00, 0x01, 1, 42];
        AgentMessage message = AgentMessage.FromBytes(data);

        data[3] = 0;

        Assert.Equal([42], message.Payload);
    }

    [Theory]
    [InlineData("")]
    [InlineData("gg wp")]
    [InlineData("кириллица ✓")]
    public void PayloadIsDecodedAsUtf8(string text)
    {
        AgentMessage message = new(1, MessageType.PlayerChat, Encoding.UTF8.GetBytes(text));

        Assert.Equal(text, message.GetPayloadAsString());
    }

    [Fact]
    public void JsonMessageUsesTheProtocolPropertyNamesAndOmitsNullValues()
    {
        AgentMessage message = AgentMessage.CreateJson(5, MessageType.GrantRole,
            new GrantRoleRequest { SteamId = 76561198000000001, Role = null });

        Assert.Equal(5, message.MessageId);
        Assert.Equal(MessageType.GrantRole, message.Type);
        Assert.Equal("""{"steam_id":76561198000000001}""", message.GetPayloadAsString());
    }

    [Fact]
    public void JsonPayloadIsReadIgnoringPropertyNameCaseAndUnknownProperties()
    {
        AgentMessage message = Message("""{"STEAM_ID":76561198000000001,"Reason":"BANNED","duration":{"minutes":5}}""");

        KickPlayerRequest? request = message.GetPayloadAsJson<KickPlayerRequest>();

        Assert.NotNull(request);
        Assert.Equal(76561198000000001UL, request.SteamId);
        Assert.Equal(KickReason.BANNED, request.Reason);
    }

    [Fact]
    public void EmptyPayloadReadsAsNoValue()
    {
        AgentMessage message = new(1, MessageType.KickPlayer);

        Assert.Null(message.GetPayloadAsJson<KickPlayerRequest>());
        Assert.Null(message.GetPayloadAsJsonSafe<KickPlayerRequest>());
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("""{"steam_id":"76561198000000001"}""")]
    [InlineData("""{"steam_id":-1}""")]
    public void InvalidJsonFailsToReadUnlessReadSafely(string payload)
    {
        AgentMessage message = Message(payload);

        Assert.ThrowsAny<JsonException>(() => message.GetPayloadAsJson<KickPlayerRequest>());
        Assert.Null(message.GetPayloadAsJsonSafe<KickPlayerRequest>());
    }

    [Theory]
    [InlineData(MessageType.Connect, 1)]
    [InlineData(MessageType.Report, 2)]
    [InlineData(MessageType.PlayerConnect, 3)]
    [InlineData(MessageType.PlayerDisconnect, 4)]
    [InlineData(MessageType.PlayerChat, 11)]
    [InlineData(MessageType.KickPlayer, 12)]
    [InlineData(MessageType.RoundStart, 13)]
    [InlineData(MessageType.GrantRole, 14)]
    [InlineData(MessageType.SetRconPassword, 15)]
    [InlineData(MessageType.AdminKickPlayer, 16)]
    [InlineData(MessageType.AdminBanPlayer, 17)]
    [InlineData(MessageType.ChangeMap, 18)]
    [InlineData(MessageType.Disconnect, 19)]
    [InlineData(MessageType.MapChange, 20)]
    public void MessageTypeCodesMatchTheProtocol(MessageType type, byte typeCode)
    {
        Assert.Equal(typeCode, (byte)type);
        Assert.Equal(13, Enum.GetValues<MessageType>().Length);
    }

    private static AgentMessage Message(string payload) => new(-1, MessageType.KickPlayer, Encoding.UTF8.GetBytes(payload));
}
