using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using RconixAgent.Protocol;
using RconixAgent.Protocol.Models;
using Xunit;

namespace RconixAgent.Tests;

public class ProtocolTests
{
    [Fact]
    public void ConsoleLogsEncodeUnsignedEpochSecondsAndUtf8WithoutJson()
    {
        byte[] bytes = RconixAgent.Services.ConsoleLogService.EncodeLog("é\n", 4_026_531_840);
        Assert.Equal(Convert.FromHexString("F0000000C3A90A"), bytes);
        AgentMessage message = new(1, MessageType.ConsoleLog, bytes);
        Assert.Equal(bytes, AgentMessage.FromBytes(message.ToBytes()).Payload);
        Assert.Equal(MessageType.SendConsoleLogs, (MessageType)10);
    }

    [Fact]
    public void ReportSerializesTotalMemoryInBytes()
    {
        ReportPayload payload = new()
        {
            MemoryInfo = new MemoryInfo { TotalMemory = 8589934592 },
            Players = [],
            Plugins = []
        };
        AgentMessage message = AgentMessage.CreateJson(1, MessageType.Report, payload);

        Assert.Contains("\"total_memory\":8589934592", Encoding.UTF8.GetString(message.Payload), StringComparison.Ordinal);
        using JsonDocument json = JsonDocument.Parse(message.Payload);
        Assert.False(json.RootElement.TryGetProperty("total_memory", out _));
        Assert.Equal(8589934592, json.RootElement.GetProperty("memory_info").GetProperty("total_memory").GetInt64());
        Assert.Equal(payload.MemoryInfo.TotalMemory, message.GetPayloadAsJson<ReportPayload>()!.MemoryInfo.TotalMemory);
    }

    [Fact]
    public void Test_Header_Layout_And_Endianness()
    {
        short expectedId = 42;
        byte expectedType = (byte)MessageType.Connect; // 1
        byte[] payload = Encoding.UTF8.GetBytes("{\"test\": true}");

        var msg = new AgentMessage(expectedId, expectedType, payload);
        byte[] bytes = msg.ToBytes();

        // Total length must be 2 + 1 + payload.Length
        Assert.Equal(3 + payload.Length, bytes.Length);

        // First 2 bytes: int16 Big-Endian
        short parsedId = BinaryPrimitives.ReadInt16BigEndian(bytes.AsSpan(0, 2));
        Assert.Equal(expectedId, parsedId);

        // Next byte: message type
        Assert.Equal(expectedType, bytes[2]);

        // Remaining bytes: payload
        string parsedJson = Encoding.UTF8.GetString(bytes.AsSpan(3));
        Assert.Equal("{\"test\": true}", parsedJson);
    }

    [Fact]
    public void Test_Server_Negative_Message_Id()
    {
        // "For the messages, that are sent from the server, negative ID will be used."
        short serverId = -105;
        byte typeCode = (byte)MessageType.ExecCommand;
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
        short messageId = 999;
        byte[] binaryData = new byte[] { 0xDE, 0xAD, 0xBE, 0xEF, 0x01, 0x02, 0x03, 0x04 };

        var msg = AgentMessage.CreateBinary(messageId, MessageType.ReadFile, binaryData);
        byte[] serialized = msg.ToBytes();

        var restored = AgentMessage.FromBytes(serialized);
        Assert.Equal(messageId, restored.MessageId);
        Assert.Equal(MessageType.ReadFile, restored.Type);
        Assert.Equal(binaryData, restored.Payload);
    }

    [Fact]
    public void Test_Json_Payload_Serialization()
    {
        short messageId = 1;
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
            MemoryInfo = new MemoryInfo { WorkingSetBytes = 104857600, TotalMemory = 8L * 1024 * 1024 * 1024 },
            Players = new List<PlayerInfo>()
            {
                new PlayerInfo
                {
                    Slot = 0,
                    Nickname = "PlayerOne",
                    SteamId = "76561198000000000",
                    Ping = 25,
                    Kills = 10,
                    Deaths = 3,
                    Team = PlayerTeam.CT
                }
            },
            Plugins = new List<PluginInfo>()
            {
                new PluginInfo
                {
                    Name = "RconixAgent",
                    Version = "1.0.0",
                    Author = "Rconix",
                    Description = "Agent",
                    Path = "plugins/RconixAgent"
                }
            }
        };

        var msg = AgentMessage.CreateJson(messageId, MessageType.Connect, connectPayload);
        var deserialized = AgentMessage.FromBytes(msg.ToBytes());

        Assert.Equal(messageId, deserialized.MessageId);
        Assert.Equal(MessageType.Connect, deserialized.Type);

        using JsonDocument json = JsonDocument.Parse(deserialized.Payload);
        Assert.False(json.RootElement.TryGetProperty("total_memory", out _));
        Assert.Equal(8589934592, json.RootElement.GetProperty("memory_info").GetProperty("total_memory").GetInt64());
        var restoredPayload = deserialized.GetPayloadAsJson<ConnectPayload>();
        Assert.NotNull(restoredPayload);
        Assert.Equal("secret-token-123", restoredPayload.AuthToken);
        Assert.Equal("2.0.0-dev+1313", restoredPayload.MetamodVersion);
        Assert.Equal("de_mirage", restoredPayload.Map);
        Assert.Equal(8L * 1024 * 1024 * 1024, restoredPayload.MemoryInfo.TotalMemory);
        Assert.Single(restoredPayload.Players);
        Assert.Equal("PlayerOne", restoredPayload.Players[0].Nickname);
        Assert.Equal(PlayerTeam.CT, restoredPayload.Players[0].Team);
        Assert.Single(restoredPayload.Plugins);
        Assert.Equal("RconixAgent", restoredPayload.Plugins[0].Name);
    }
}
