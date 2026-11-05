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
    public void ReportSerializesRoundInProgressWithTeamScores()
    {
        ReportPayload payload = new()
        {
            Round = RoundInfo.FromRoundsPlayed(12, 7, 5),
            Players = [],
            Plugins = []
        };
        AgentMessage message = AgentMessage.CreateJson(1, MessageType.Report, payload);

        using JsonDocument json = JsonDocument.Parse(message.Payload);
        JsonElement round = json.RootElement.GetProperty("round");
        Assert.Equal(13, round.GetProperty("number").GetInt32());
        Assert.Equal(7, round.GetProperty("ct_score").GetInt32());
        Assert.Equal(5, round.GetProperty("t_score").GetInt32());
    }

    [Fact]
    public void ConnectSerializesRoundInProgress()
    {
        ConnectPayload payload = new()
        {
            AuthToken = "token",
            AgentVersion = "1.0.0",
            Round = RoundInfo.FromRoundsPlayed(4, 3, 1)
        };
        AgentMessage message = AgentMessage.CreateJson(1, MessageType.Connect, payload);

        using JsonDocument json = JsonDocument.Parse(message.Payload);
        JsonElement round = json.RootElement.GetProperty("round");
        Assert.Equal(5, round.GetProperty("number").GetInt32());
        Assert.Equal(3, round.GetProperty("ct_score").GetInt32());
        Assert.Equal(1, round.GetProperty("t_score").GetInt32());
    }

    [Theory]
    [InlineData(true, null)]
    [InlineData(true, "Xv8q-2LmT-r9Wd-Kp4z")]
    [InlineData(false, null)]
    public void ConnectAlwaysTellsWhetherRconIsManagedAndSendsThePasswordOnlyWhenKnown(bool managed,
        string? password)
    {
        ConnectPayload payload = new()
        {
            AuthToken = "token",
            AgentVersion = "1.0.0",
            RconManagementEnabled = managed,
            RconPassword = password
        };
        AgentMessage message = AgentMessage.CreateJson(1, MessageType.Connect, payload);

        using JsonDocument json = JsonDocument.Parse(message.Payload);
        Assert.Equal(managed, json.RootElement.GetProperty("rcon_management_enabled").GetBoolean());
        Assert.Equal(password != null, json.RootElement.TryGetProperty("rcon_password", out JsonElement sent));
        if (password != null)
        {
            Assert.Equal(password, sent.GetString());
        }
    }

    [Fact]
    public void RoundStartIsSentAsItsOwnMessageType()
    {
        AgentMessage message = AgentMessage.CreateJson(1, MessageType.RoundStart, RoundInfo.FromRoundsPlayed(0, 0, 0));

        Assert.Equal(13, message.TypeCode);
        Assert.Equal("{\"number\":1,\"ct_score\":0,\"t_score\":0}", Encoding.UTF8.GetString(message.Payload));
    }

    [Theory]
    [InlineData("\"BANNED\"", KickReason.BANNED)]
    [InlineData("\"TEMP_BAN\"", "TEMP_BAN")]
    [InlineData("null", null)]
    public void KickRequestKeepsReasonAsSentByServer(string reason, string? expected)
    {
        AgentMessage message = new(-1, MessageType.KickPlayer,
            Encoding.UTF8.GetBytes($$$"""{"steam_id":76561198000000000,"reason":{{{reason}}},"duration":{"minutes":5}}"""));
        KickPlayerRequest? request = message.GetPayloadAsJsonSafe<KickPlayerRequest>();
        Assert.NotNull(request);
        Assert.Equal(76561198000000000UL, request.SteamId);
        Assert.Equal(expected, request.Reason);
    }

    [Theory]
    [InlineData("\"MODERATOR\"", "MODERATOR")]
    [InlineData("null", null)]
    public void GrantRoleRequestKeepsRoleAsSentByServer(string role, string? expected)
    {
        AgentMessage message = new(-1, MessageType.GrantRole,
            Encoding.UTF8.GetBytes($$$"""{"steam_id":76561198000000000,"role":{{{role}}}}"""));
        GrantRoleRequest? request = message.GetPayloadAsJsonSafe<GrantRoleRequest>();
        Assert.NotNull(request);
        Assert.Equal(MessageType.GrantRole, (MessageType)14);
        Assert.Equal(76561198000000000UL, request.SteamId);
        Assert.Equal(expected, request.Role);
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
        byte typeCode = (byte)MessageType.KickPlayer;
        byte[] rawPayload = Encoding.UTF8.GetBytes("{\"steam_id\":76561198000000000}");

        var serverMsg = new AgentMessage(serverId, typeCode, rawPayload);
        byte[] bytes = serverMsg.ToBytes();

        var deserialized = AgentMessage.FromBytes(bytes);
        Assert.Equal(serverId, deserialized.MessageId);
        Assert.True(deserialized.MessageId < 0);
        Assert.Equal(MessageType.KickPlayer, deserialized.Type);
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
                    SteamId = 76561198000000000UL,
                    Ping = 25,
                    Kills = 10,
                    Deaths = 3,
                    Team = PlayerTeam.CT
                },
                new PlayerInfo
                {
                    Slot = 1,
                    Nickname = "Albert",
                    IsBot = true,
                    Team = PlayerTeam.T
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
        Assert.False(json.RootElement.TryGetProperty("send_console_logs", out _));
        Assert.False(json.RootElement.TryGetProperty("allow_remote_exec", out _));
        Assert.False(json.RootElement.TryGetProperty("total_memory", out _));
        Assert.Equal(8589934592, json.RootElement.GetProperty("memory_info").GetProperty("total_memory").GetInt64());
        var restoredPayload = deserialized.GetPayloadAsJson<ConnectPayload>();
        Assert.NotNull(restoredPayload);
        Assert.Equal("secret-token-123", restoredPayload.AuthToken);
        Assert.Equal("2.0.0-dev+1313", restoredPayload.MetamodVersion);
        Assert.Equal("de_mirage", restoredPayload.Map);
        Assert.Equal(8L * 1024 * 1024 * 1024, restoredPayload.MemoryInfo.TotalMemory);
        JsonElement players = json.RootElement.GetProperty("players");
        Assert.Equal(76561198000000000UL, players[0].GetProperty("steam_id").GetUInt64());
        Assert.False(players[0].GetProperty("is_bot").GetBoolean());
        Assert.Equal(0UL, players[1].GetProperty("steam_id").GetUInt64());
        Assert.True(players[1].GetProperty("is_bot").GetBoolean());
        Assert.Equal(2, restoredPayload.Players.Count);
        Assert.Equal("PlayerOne", restoredPayload.Players[0].Nickname);
        Assert.Equal(PlayerTeam.CT, restoredPayload.Players[0].Team);
        Assert.Single(restoredPayload.Plugins);
        Assert.Equal("RconixAgent", restoredPayload.Plugins[0].Name);
    }
}
