using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using RconixAgent.Logging;

namespace RconixAgent.Tests.Logging;

public sealed class LevelFilteringLoggerTests
{
    private readonly FakeLogger _inner = new();

    public LevelFilteringLoggerTests()
    {
        // As CounterStrikeSharp, which always drops debug and trace messages
        _inner.ControlLevel(LogLevel.Trace, false);
        _inner.ControlLevel(LogLevel.Debug, false);
    }

    [Fact]
    public void MessagesBelowTheConfiguredLevelAreDropped()
    {
        LevelFilteringLogger logger = new(_inner, LogLevel.Warning);

        logger.LogInformation("Info");
        logger.LogWarning("Warning");

        Assert.False(logger.IsEnabled(LogLevel.Information));
        FakeLogRecord record = Assert.Single(_inner.Collector.GetSnapshot());
        Assert.Equal(LogLevel.Warning, record.Level);
        Assert.Equal("Warning", record.Message);
    }

    [Fact]
    public void DebugMessagesTheInnerLoggerWouldDropAreWrittenAsInformationTaggedWithTheirLevel()
    {
        LevelFilteringLogger logger = new(_inner, LogLevel.Debug);
        InvalidOperationException failure = new("Boom");

        logger.LogDebug(failure, "Sent message {Id}", 7);
        logger.LogTrace("Trace");

        Assert.True(logger.IsEnabled(LogLevel.Debug));
        FakeLogRecord record = Assert.Single(_inner.Collector.GetSnapshot());
        Assert.Equal(LogLevel.Information, record.Level);
        Assert.Equal("[Debug] Sent message 7", record.Message);
        Assert.Same(failure, record.Exception);
    }

    [Fact]
    public void DebugMessagesAreWrittenAtTheirLevelWhenTheInnerLoggerWritesThem()
    {
        _inner.ControlLevel(LogLevel.Debug, true);
        LevelFilteringLogger logger = new(_inner, LogLevel.Debug);

        logger.LogDebug("Debug");

        FakeLogRecord record = Assert.Single(_inner.Collector.GetSnapshot());
        Assert.Equal(LogLevel.Debug, record.Level);
        Assert.Equal("Debug", record.Message);
    }

    [Fact]
    public void ExpectedFailuresAreLoggedWithoutTheirStackTraceBelowTheDebugLevel()
    {
        LevelFilteringLogger logger = new(_inner, LogLevel.Information);
        IOException failure = new("Unable to connect", new InvalidOperationException("Connection refused"));

        logger.LogExpectedFailure(LogLevel.Warning, failure, "Could not connect to {Uri}", "wss://example");

        FakeLogRecord record = Assert.Single(_inner.Collector.GetSnapshot());
        Assert.Equal(LogLevel.Warning, record.Level);
        Assert.Equal("Could not connect to wss://example: Unable to connect: Connection refused", record.Message);
        Assert.Null(record.Exception);
    }

    [Fact]
    public void ExpectedFailuresAreLoggedWithTheirStackTraceAtTheDebugLevel()
    {
        LevelFilteringLogger logger = new(_inner, LogLevel.Debug);
        IOException failure = new("Unable to connect");

        logger.LogExpectedFailure(LogLevel.Warning, failure, "Could not connect");

        Assert.Same(failure, Assert.Single(_inner.Collector.GetSnapshot()).Exception);
    }
}
