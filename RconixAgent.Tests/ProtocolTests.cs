using System;
using System.Buffers.Binary;
using System.Text;
using RconixAgent.Protocol;
using RconixAgent.Protocol.Models;
using Xunit;

namespace RconixAgent.Tests;

public class ProtocolTests
{
    [Fact]
    public void Test_Header_Layout_And_Endianness()
    {
        int expectedId = 42;
        short expectedType = (short)MessageType.Connect; // 1
        byte[] payload = Encoding.UTF8.GetBytes("{\"test\": true}");

        var msg = new AgentMessage(expectedId, expectedType, payload);
        byte[] bytes = msg.ToBytes();

        // Total length must be 4 + 2 + payload.Length
        Assert.Equal(6 + payload.Length, bytes.Length);

        // First 4 bytes: int32 Big-Endian
        int parsedId = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(0, 4));
        Assert.Equal(expectedId, parsedId);

        // Next 2 bytes: int16 Big-Endian
        short parsedType = BinaryPrimitives.ReadInt16BigEndian(bytes.AsSpan(4, 2));
        Assert.Equal(expectedType, parsedType);

        // Remaining bytes: payload
        string parsedJson = Encoding.UTF8.GetString(bytes.AsSpan(6));
        Assert.Equal("{\"test\": true}", parsedJson);
    }

    [Fact]
    public void Test_Server_Negative_Message_Id()
    {
        // "For the messages, that are sent from the server, negative ID will be used."
        int serverId = -105;
        short typeCode = (short)MessageType.ExecCommand;
        byte[] rawPayload = Encoding.UTF8.GetBytes("{\"command\":\"changelevel de_dust2\"}");

        var serverMsg = new AgentMessage(serverId, typeCode, rawPayload);
        byte[] bytes = serverMsg.ToBytes();

        var deserialized = AgentMessage.FromBytes(bytes);
        Assert.Equal(serverId, deserialized.MessageId);
        Assert.True(deserialized.MessageId < 0);
        Assert.Equal(MessageType.ExecCommand, deserialized.Type);
    }

    [Fact]
    public void Test_Binary_Payload_Serialization()
    {
        // For transmitting file content as raw byte array
        int messageId = 999;
        byte[] binaryData = new byte[] { 0xDE, 0xAD, 0xBE, 0xEF, 0x01, 0x02, 0x03, 0x04 };

        var msg = AgentMessage.CreateBinary(messageId, MessageType.ReadFileResponse, binaryData);
        byte[] serialized = msg.ToBytes();

        var restored = AgentMessage.FromBytes(serialized);
        Assert.Equal(messageId, restored.MessageId);
        Assert.Equal(MessageType.ReadFileResponse, restored.Type);
        Assert.Equal(binaryData, restored.Payload);
    }

    [Fact]
    public void Test_Json_Payload_Serialization()
    {
        int messageId = 1;
        var connectPayload = new ConnectPayload
        {
            AuthToken = "secret-token-123",
            AgentVersion = "1.0.0",
            CounterStrikeVersion = "1.40.0.0",
            CounterStrikeSharpVersion = "1.0.360",
            MetamodVersion = "2.0.0-dev+1313",
            MaxPlayersLimit = 32,
            Map = "de_mirage",
            ServerIp = "127.0.0.1",
            Port = 27015,
            CpuUsage = 15.5,
            MemoryUsage = new MemoryInfo { WorkingSetBytes = 104857600 },
            Players = new()
            {
                new PlayerInfo
                {
                    Slot = 0,
                    Nickname = "PlayerOne",
                    SteamId = "76561198000000000",
                    Ping = 25,
                    Kills = 10,
                    Deaths = 3,
                    Team = "CT"
                }
            },
            Plugins = new()
            {
                new PluginInfo
                {
                    Name = "RconixAgent",
                    Version = "1.0.0"
                }
            }
        };

        var msg = AgentMessage.CreateJson(messageId, MessageType.Connect, connectPayload);
        var deserialized = AgentMessage.FromBytes(msg.ToBytes());

        Assert.Equal(messageId, deserialized.MessageId);
        Assert.Equal(MessageType.Connect, deserialized.Type);

        var restoredPayload = deserialized.GetPayloadAsJson<ConnectPayload>();
        Assert.NotNull(restoredPayload);
        Assert.Equal("secret-token-123", restoredPayload.AuthToken);
        Assert.Equal("2.0.0-dev+1313", restoredPayload.MetamodVersion);
        Assert.Equal("de_mirage", restoredPayload.Map);
        Assert.Single(restoredPayload.Players);
        Assert.Equal("PlayerOne", restoredPayload.Players[0].Nickname);
        Assert.Equal("CT", restoredPayload.Players[0].Team);
        Assert.Single(restoredPayload.Plugins);
        Assert.Equal("RconixAgent", restoredPayload.Plugins[0].Name);
    }
}
