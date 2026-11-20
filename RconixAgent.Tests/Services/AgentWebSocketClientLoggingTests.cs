using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using RconixAgent.Config;
using RconixAgent.Protocol.Models;
using RconixAgent.Services;
using RconixAgent.Tests.Support;

namespace RconixAgent.Tests.Services;

public sealed class AgentWebSocketClientLoggingTests : IDisposable
{
    private readonly FakeLogger _logger = new();
    private readonly AgentWebSocketClient _client;

    public AgentWebSocketClientLoggingTests()
    {
        _logger.ControlLevel(LogLevel.Debug, false);
        _logger.ControlLevel(LogLevel.Trace, false);
        // Nothing listens on port 1, so every attempt is refused
        AgentConfig config = new() { ServerUrl = "ws://127.0.0.1:1/agent" };
        _client = new AgentWebSocketClient(config,
            _ => Task.FromResult(new ConnectPayload { AuthToken = "token", AgentVersion = "1.0.0" }), _logger)
        {
            ReconnectDelay = TimeSpan.FromMilliseconds(50)
        };
    }

    [Fact]
    public async Task UnreachableServerIsLoggedOnceAsAWarningWithoutTheStackTrace()
    {
        _logger.ControlLevel(LogLevel.Debug, true);
        _client.Start((_, _) => { });

        await TestExtensions.WaitUntilAsync(() =>
            _logger.Collector.GetSnapshot().Count(record => record.Message.StartsWith("Could not connect", StringComparison.Ordinal)) >= 3);

        List<FakeLogRecord> failures = _logger.Collector.GetSnapshot()
            .Where(record => record.Message.StartsWith("Could not connect", StringComparison.Ordinal)).ToList();
        Assert.Equal(LogLevel.Warning, failures[0].Level);
        Assert.Contains("Could not connect to the agent server ws://127.0.0.1:1/agent, retrying every 0.05s: ", failures[0].Message,
            StringComparison.Ordinal);
        Assert.All(failures.Skip(1), record => Assert.Equal(LogLevel.Debug, record.Level));
    }

    [Fact]
    public async Task UnreachableServerIsLoggedWithoutTheStackTraceBelowTheDebugLevel()
    {
        _client.Start((_, _) => { });

        await TestExtensions.WaitUntilAsync(() =>
            _logger.Collector.GetSnapshot().Any(record => record.Message.StartsWith("Could not connect", StringComparison.Ordinal)));

        FakeLogRecord failure = Assert.Single(_logger.Collector.GetSnapshot(),
            record => record.Message.StartsWith("Could not connect", StringComparison.Ordinal));
        Assert.Equal(LogLevel.Warning, failure.Level);
        Assert.Null(failure.Exception);
    }

    public void Dispose() => _client.Dispose();
}
