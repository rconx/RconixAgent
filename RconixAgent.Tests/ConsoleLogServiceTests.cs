using System;
using Microsoft.Extensions.Logging.Abstractions;
using RconixAgent.Config;
using RconixAgent.Protocol;
using RconixAgent.Protocol.Models;
using RconixAgent.Services;
using RconixAgent.Handlers;
using Xunit;

namespace RconixAgent.Tests;

public sealed class ConsoleLogServiceTests
{
    [Fact]
    public void UsesTheRequestedDurationAndIgnoresNonPositiveDurations()
    {
        ManualTime time = new();
        using AgentWebSocketClient client = new(new AgentConfig(), () => System.Threading.Tasks.Task.FromResult(new ConnectPayload { AuthToken = "test", AgentVersion = "test" }), NullLogger.Instance);
        using ConsoleLogService logs = new(client, NullLogger.Instance, time);
        MessageDispatcher dispatcher = new(null!, null!, NullLogger.Instance, logs);
        Assert.False(logs.IsStreaming);
        dispatcher.Dispatch(AgentMessage.CreateJson(-1, MessageType.SendConsoleLogs, new { duration = 45 }));
        Assert.True(logs.IsStreaming);
        time.Now += 15;
        dispatcher.Dispatch(AgentMessage.CreateJson(-2, MessageType.SendConsoleLogs, new { duration = 60 }));
        time.Now += 16;
        Assert.True(logs.IsStreaming);
        dispatcher.Dispatch(AgentMessage.CreateJson(-3, MessageType.SendConsoleLogs, new { duration = 0 }));
        dispatcher.Dispatch(AgentMessage.CreateJson(-4, MessageType.SendConsoleLogs, new { duration = -1 }));
        time.Now += 44;
        Assert.False(logs.IsStreaming);
    }

    private sealed class ManualTime : TimeProvider
    {
        public long Now { get; set; } = 1;
        public override long TimestampFrequency => 1;
        public override long GetTimestamp() => Now;
    }
}
