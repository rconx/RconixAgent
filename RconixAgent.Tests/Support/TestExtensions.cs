using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;

namespace RconixAgent.Tests.Support;

internal static class TestExtensions
{
    public static void AssertLogged(this FakeLogger logger, LogLevel level, string messagePart) =>
        Assert.Contains(logger.Collector.GetSnapshot(),
            record => record.Level == level && record.Message.Contains(messagePart, StringComparison.Ordinal));

    public static void AssertNotLogged(this FakeLogger logger, string messagePart) =>
        Assert.DoesNotContain(logger.Collector.GetSnapshot(),
            record => record.Message.Contains(messagePart, StringComparison.Ordinal));

    /// <summary>
    /// Waits until a condition, which another thread makes true, holds.
    /// </summary>
    public static async Task WaitUntilAsync(Func<bool> condition)
    {
        using CancellationTokenSource timeout = new(AgentServer.Timeout);
        while (!condition())
        {
            await Task.Delay(10, timeout.Token);
        }
    }
}
