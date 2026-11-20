using Microsoft.Extensions.Logging;

namespace RconixAgent.Logging;

/// <summary>
/// Applies the log level of the agent config to the logger of CounterStrikeSharp, which always drops debug and trace
/// messages. A message the inner logger would drop is written at the information level instead, tagged with its own
/// level, so that the agent's debug and trace logging can be turned on from its config alone.
/// </summary>
public sealed class LevelFilteringLogger : ILogger
{
    private readonly ILogger _inner;
    private readonly LogLevel _minimumLevel;

    public LevelFilteringLogger(ILogger inner, LogLevel minimumLevel)
    {
        _inner = inner;
        _minimumLevel = minimumLevel;
    }

    public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None && logLevel >= _minimumLevel;

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => _inner.BeginScope(state);

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        if (!IsEnabled(logLevel))
        {
            return;
        }

        if (_inner.IsEnabled(logLevel))
        {
            _inner.Log(logLevel, eventId, state, exception, formatter);
            return;
        }

        // Only below the information level, which CounterStrikeSharp always writes
        string message = $"[{logLevel}] {formatter(state, exception)}";
        _inner.Log(LogLevel.Information, eventId, message, exception, (text, _) => text);
    }
}
