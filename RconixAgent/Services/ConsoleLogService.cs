using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using RconixAgent.Config;
using RconixAgent.Protocol;
using RconixAgent.Protocol.Models;

namespace RconixAgent.Services;

/// <summary>
/// Service that intercepts console and logger output and streams logs to the WebSocket server.
/// </summary>
public sealed class ConsoleLogService : IDisposable
{
    private readonly AgentConfig _config;
    private readonly Func<AgentMessage, ValueTask> _sendAsync;
    private readonly ILogger _pluginLogger;

    private readonly Channel<ConsoleLogPayload> _logChannel = Channel.CreateBounded<ConsoleLogPayload>(new BoundedChannelOptions(2000)
    {
        FullMode = BoundedChannelFullMode.DropOldest
    });

    private readonly CancellationTokenSource _cts = new();
    private Task? _processingTask;
    private TextWriter? _originalConsoleOut;
    private ConsoleLogCaptureWriter? _captureWriter;
    private int _logCounter = 10000;

    public ConsoleLogService(AgentConfig config, Func<AgentMessage, ValueTask> sendAsync, ILogger pluginLogger)
    {
        _config = config;
        _sendAsync = sendAsync;
        _pluginLogger = pluginLogger;
    }

    public void Start()
    {
        if (!_config.SendConsoleLogs)
        {
            return;
        }

        // Hook Console.Out
        try
        {
            _originalConsoleOut = Console.Out;
            _captureWriter = new ConsoleLogCaptureWriter(_originalConsoleOut, EnqueueLog);
            Console.SetOut(_captureWriter);
        }
        catch (Exception ex)
        {
            _pluginLogger.LogWarning(ex, "Failed to hook Console.Out");
        }

        // Start background flushing task
        _processingTask = Task.Run(ProcessLogsAsync);
    }

    public void EnqueueLog(string message, string level = "INFO")
    {
        if (!_config.SendConsoleLogs) return;
        if (string.IsNullOrWhiteSpace(message)) return;

        // Skip internal agent log echo to prevent recursion loops
        if (message.Contains("[RconixAgent]", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("[rconix]", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("[CsSharpAgent]", StringComparison.OrdinalIgnoreCase)) return;

        var payload = new ConsoleLogPayload
        {
            Message = message.TrimEnd(),
            Level = level,
            Timestamp = DateTime.UtcNow.ToString("o")
        };

        _logChannel.Writer.TryWrite(payload);
    }

    private async Task ProcessLogsAsync()
    {
        var reader = _logChannel.Reader;
        var token = _cts.Token;

        try
        {
            while (await reader.WaitToReadAsync(token).ConfigureAwait(false))
            {
                while (reader.TryRead(out var logItem))
                {
                    try
                    {
                        int id = Interlocked.Increment(ref _logCounter);
                        var msg = AgentMessage.CreateJson(id, MessageType.ConsoleLog, logItem);
                        await _sendAsync(msg).ConfigureAwait(false);
                    }
                    catch
                    {
                        // Network error or client disconnected; ignore dropped logs
                    }
                }

                // Brief pause to allow log batching and prevent WebSocket flooding
                await Task.Delay(50, token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Expected on stop
        }
        catch (Exception ex)
        {
            _pluginLogger.LogError(ex, "Error in ConsoleLogService processing loop");
        }
    }

    public void Dispose()
    {
        _cts.Cancel();

        // Restore Console.Out
        if (_originalConsoleOut != null)
        {
            try
            {
                Console.SetOut(_originalConsoleOut);
            }
            catch
            {
                // Ignore
            }
        }

        _captureWriter?.Dispose();
        _cts.Dispose();
    }
}

/// <summary>
/// A TextWriter decorator that splits output by lines and invokes a callback while still writing to the underlying console.
/// </summary>
public sealed class ConsoleLogCaptureWriter : TextWriter
{
    private readonly TextWriter _inner;
    private readonly Action<string, string> _onLine;
    private readonly StringBuilder _lineBuffer = new();
    private readonly object _lock = new();

    public override Encoding Encoding => _inner.Encoding;

    public ConsoleLogCaptureWriter(TextWriter inner, Action<string, string> onLine)
    {
        _inner = inner;
        _onLine = onLine;
    }

    public override void Write(char value)
    {
        _inner.Write(value);

        lock (_lock)
        {
            if (value == '\n')
            {
                FlushBufferedLine();
            }
            else if (value != '\r')
            {
                _lineBuffer.Append(value);
            }
        }
    }

    public override void Write(string? value)
    {
        _inner.Write(value);

        if (string.IsNullOrEmpty(value)) return;

        lock (_lock)
        {
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (c == '\n')
                {
                    FlushBufferedLine();
                }
                else if (c != '\r')
                {
                    _lineBuffer.Append(c);
                }
            }
        }
    }

    public override void WriteLine(string? value)
    {
        _inner.WriteLine(value);

        lock (_lock)
        {
            if (!string.IsNullOrEmpty(value))
            {
                _lineBuffer.Append(value);
            }
            FlushBufferedLine();
        }
    }

    private void FlushBufferedLine()
    {
        if (_lineBuffer.Length > 0)
        {
            string line = _lineBuffer.ToString();
            _lineBuffer.Clear();
            _onLine(line, "INFO");
        }
    }

    public override void Flush()
    {
        _inner.Flush();
        lock (_lock)
        {
            FlushBufferedLine();
        }
    }
}
