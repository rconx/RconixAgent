using System.Text.Json;
using RconixAgent.Protocol;
using RconixAgent.Protocol.Models;
using Xunit;

namespace RconixAgent.Tests;

public class DisconnectReasonTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(55)]
    [InlineData(65535)]
    public void DisconnectReasonIsAJsonInteger(int reason)
    {
        PlayerDisconnectedEventPayload payload = new()
        {
            Slot = 7,
            SteamId = "76561198000000001",
            Reason = reason,
            Timestamp = 1792300000000
        };
        AgentMessage message = AgentMessage.CreateJson(42, MessageType.PlayerDisconnect, payload);
        AgentMessage restored = AgentMessage.FromBytes(message.ToBytes());
        using JsonDocument json = JsonDocument.Parse(restored.Payload);
        JsonElement value = json.RootElement.GetProperty("reason");

        Assert.Equal(JsonValueKind.Number, value.ValueKind);
        Assert.Equal(reason, value.GetInt32());
        Assert.Equal(MessageType.PlayerDisconnect, restored.Type);
        Assert.Equal(7, json.RootElement.GetProperty("slot").GetInt32());
        Assert.Equal(payload.SteamId, json.RootElement.GetProperty("steam_id").GetString());
        Assert.Equal(payload.Timestamp, json.RootElement.GetProperty("timestamp").GetInt64());
        Assert.Equal(reason, restored.GetPayloadAsJson<PlayerDisconnectedEventPayload>()?.Reason);
    }
}
