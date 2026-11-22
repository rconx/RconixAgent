using Microsoft.Extensions.Logging;

namespace RconixAgent.Logging;

public static class LoggerExtensions
{
    /// <summary>
    /// Logs a failure that is expected in normal operation, e.g. when the agent server is unreachable: the message
    /// ends with the error of the exception, whose stack trace is logged only when debug logging is enabled.
    /// Unexpected failures are logged with their exception instead, so that they can be investigated.
    /// </summary>
    /// <param name="message">A message template, without a trailing period.</param>
    public static void LogExpectedFailure(this ILogger logger, LogLevel level, Exception exception, string message,
        params object?[] args)
    {
        if (!logger.IsEnabled(level))
        {
            return;
        }

#pragma warning disable CA2254, S2629 // The template is built from the constant template of the caller
        logger.Log(level, logger.IsEnabled(LogLevel.Debug) ? exception : null, message + ": {Error}",
            [.. args, DescribeError(exception)]);
#pragma warning restore CA2254, S2629
    }

    /// <summary>
    /// Describes an exception and its inner exceptions in one line, e.g.
    /// "Unable to connect to the remote server: Connection refused (agent.rconix.gg:443)".
    /// </summary>
    public static string DescribeError(Exception exception)
    {
        List<string> messages = [];
        for (Exception? current = exception; current != null; current = current.InnerException)
        {
            // Its message only repeats those of the exceptions it holds, the first of which comes next
            if (current is AggregateException { InnerException: not null })
            {
                continue;
            }

            string text = string.IsNullOrWhiteSpace(current.Message) ? current.GetType().Name : current.Message.Trim();
            if (!messages.Contains(text, StringComparer.Ordinal))
            {
                messages.Add(text);
            }
        }
        return string.Join(": ", messages);
    }
}
