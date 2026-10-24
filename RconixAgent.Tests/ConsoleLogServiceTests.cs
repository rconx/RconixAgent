using System.Threading.Channels;
using Microsoft.Extensions.Logging.Abstractions;
using RconixAgent.Config;
using RconixAgent.Handlers;
using RconixAgent.Protocol;
using RconixAgent.Services;

namespace RconixAgent.Tests;

public sealed class ConsoleLogServiceTests
{
    [Fact]
    public void UsesTheRequestedDurationAndIgnoresNonPositiveDurations()
    {
        ManualTime time = new();
        using ConsoleLogService logs = new(new AgentConfig(),
            NullLogger.Instance, time, (_, _) => ValueTask.CompletedTask);
        MessageDispatcher dispatcher = new(null!, null!, new ConsoleLogsHandler(logs), NullLogger.Instance);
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

    [Fact]
    public void DisabledCaptureNeverStartsStreamingOrReplacesConsoleOut()
    {
        TextWriter original = Console.Out;
        using ConsoleLogService logs = new(
            new AgentConfig { SendConsoleLogs = false }, NullLogger.Instance, TimeProvider.System,
            (_, _) => throw new InvalidOperationException("Disabled capture must not send"));
        logs.RequestStreaming(30);
        Assert.False(logs.IsStreaming);
        Assert.Same(original, Console.Out);
    }

    [Fact]
    public async Task SendsCapturedNativeOutputAsBinaryWithoutFilteringNamesOrTrimmingWhitespace()
    {
        Channel<byte[]> sent = Channel.CreateUnbounded<byte[]>();
        using ConsoleLogService logs = new(new AgentConfig(), NullLogger.Instance, new ManualTime(),
            (record, _) => { sent.Writer.TryWrite(record); return ValueTask.CompletedTask; });
        logs.EnqueueLog("inactive output");
        logs.RequestStreaming(30);
        logs.EnqueueLog("World triggered round_start\n");
        logs.EnqueueLog("[RconixAgent] engine message é\n");
        byte[] first = await sent.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        byte[] second = await sent.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(ConsoleLogService.EncodeLog("World triggered round_start\n", 4_026_531_840), first);
        Assert.Equal(ConsoleLogService.EncodeLog("[RconixAgent] engine message é\n", 4_026_531_840), second);
        Assert.False(sent.Reader.TryRead(out _));
        logs.StopStreaming();
        Assert.False(logs.IsStreaming);
        logs.RequestStreaming(30);
        Assert.True(logs.IsStreaming);
        logs.Dispose();
        logs.RequestStreaming(30);
        Assert.False(logs.IsStreaming);
    }

    [Fact]
    public async Task CancellationStopsAnInFlightSendAndDisposeIsIdempotent()
    {
        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource cancelled = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using ConsoleLogService logs = new(new AgentConfig(), NullLogger.Instance, TimeProvider.System,
            async (_, token) =>
            {
                started.TrySetResult();
                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, token);
                }
                catch (OperationCanceledException)
                {
                    cancelled.TrySetResult();
                    throw;
                }
            });
        logs.RequestStreaming(30);
        logs.EnqueueLog("native output\n");
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        logs.Dispose();
        logs.Dispose();
        await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(logs.IsStreaming);
    }

    [Fact]
    public async Task DropsQueuedLogsFromThePreviousStreamingSession()
    {
        Channel<byte[]> sent = Channel.CreateUnbounded<byte[]>();
        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int calls = 0;
        using ConsoleLogService logs = new(new AgentConfig(), NullLogger.Instance, new ManualTime(),
            async (payload, token) =>
            {
                if (Interlocked.Increment(ref calls) == 1)
                {
                    started.TrySetResult();
                    await release.Task.WaitAsync(token);
                }
                sent.Writer.TryWrite(payload);
            });
        logs.RequestStreaming(30);
        logs.EnqueueLog("in flight");
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        logs.EnqueueLog("stale queued message");
        logs.StopStreaming();
        logs.RequestStreaming(30);
        logs.EnqueueLog("new session");
        release.TrySetResult();
        byte[] first = await sent.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        byte[] second = await sent.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(ConsoleLogService.EncodeLog("in flight", 4_026_531_840), first);
        Assert.Equal(ConsoleLogService.EncodeLog("new session", 4_026_531_840), second);
        Assert.False(sent.Reader.TryRead(out _));
    }

    [Fact]
    public async Task BoundsLargeMessagesWithoutSplittingSurrogatePairs()
    {
        Channel<byte[]> sent = Channel.CreateUnbounded<byte[]>();
        using ConsoleLogService logs = new(new AgentConfig(), NullLogger.Instance, new ManualTime(),
            (record, _) => { sent.Writer.TryWrite(record); return ValueTask.CompletedTask; });
        logs.RequestStreaming(30);
        string message = new string('a', 16_383) + "🦊" + new string('é', 70_000) + "\n";
        logs.EnqueueLog(message);
        System.Text.StringBuilder result = new();
        while (result.Length < message.Length)
        {
            byte[] record = await sent.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.InRange(record.Length, 5, 65_532);
            result.Append(System.Text.Encoding.UTF8.GetString(record.AsSpan(4)));
        }
        Assert.Equal(message, result.ToString());
    }

    private sealed class ManualTime : TimeProvider
    {
        public long Now { get; set; } = 1;
        public override long TimestampFrequency => 1;
        public override long GetTimestamp() => Now;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeSeconds(4_026_531_840);
    }
}
