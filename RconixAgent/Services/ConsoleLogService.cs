using System;
using System.IO;
using System.Buffers.Binary;
using System.Text;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using RconixAgent.Protocol;
using RconixAgent.Config;

namespace RconixAgent.Services;

/// <summary>
/// Service that intercepts console and logger output and streams logs to the WebSocket server.
/// </summary>
public sealed class ConsoleLogService : IDisposable
{
    private readonly AgentWebSocketClient _wsClient;
    private readonly ILogger _pluginLogger;

    private readonly Channel<byte[]> _logChannel = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(2000)
    {
        FullMode = BoundedChannelFullMode.DropOldest
    });

    private readonly CancellationTokenSource _cts = new();
    private readonly TimeProvider _timeProvider;
    private readonly bool _enabled;
    private readonly TextWriter? _originalConsoleOut;
    private readonly ConsoleLogCaptureWriter? _captureWriter;
    private long _sendUntil;

    public ConsoleLogService(AgentWebSocketClient wsClient, ILogger pluginLogger, AgentConfig config)
        : this(wsClient, pluginLogger, TimeProvider.System, config)
    {
    }

    internal ConsoleLogService(AgentWebSocketClient wsClient, ILogger pluginLogger, TimeProvider timeProvider, AgentConfig config)
    {
        _wsClient = wsClient;
        _pluginLogger = pluginLogger;
        _timeProvider = timeProvider;
        _wsClient.Disconnected += OnDisconnected;
        _enabled = config.SendConsoleLogs;

        if (_enabled)
        {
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
            _ = Task.Run(ProcessLogsAsync, _cts.Token);
        }
    }

    public void RequestStreaming(int duration)
    {
        if (!_enabled || duration <= 0)
        {
            return;
        }
        Interlocked.Exchange(ref _sendUntil, _timeProvider.GetTimestamp() + duration * _timeProvider.TimestampFrequency);
    }

    internal bool IsStreaming
    {
        get
        {
            long until = Interlocked.Read(ref _sendUntil);
            return until != 0 && _timeProvider.GetTimestamp() - until < 0;
        }
    }

    private void OnDisconnected(object? sender, EventArgs args)
    {
        Interlocked.Exchange(ref _sendUntil, 0);
    }

    internal static byte[] EncodeLog(string message, long timestampSeconds)
    {
        byte[] bytes = new byte[4 + Encoding.UTF8.GetByteCount(message)];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, checked((uint)timestampSeconds));
        Encoding.UTF8.GetBytes(message, bytes.AsSpan(4));
        return bytes;
    }

    public void EnqueueLog(string message, string level = "INFO")
    {
        if (!IsStreaming || string.IsNullOrWhiteSpace(message))
        {
            return;
        }

        // Skip internal agent log echo to prevent recursion loops
        if (message.Contains("[RconixAgent]", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("[rconix]", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("[CsSharpAgent]", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _logChannel.Writer.TryWrite(EncodeLog(message.TrimEnd(), _timeProvider.GetUtcNow().ToUnixTimeSeconds()));
    }

    private async Task ProcessLogsAsync()
    {
        ChannelReader<byte[]> reader = _logChannel.Reader;
        CancellationToken token = _cts.Token;

        try
        {
            while (await reader.WaitToReadAsync(token).ConfigureAwait(false))
            {
                while (reader.TryRead(out byte[]? logItem))
                {
                    try
                    {
                        if (IsStreaming)
                        {
                            await _wsClient.SendBinaryAsync(MessageType.ConsoleLog, logItem, token).ConfigureAwait(false);
                        }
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
        _wsClient.Disconnected -= OnDisconnected;
        Interlocked.Exchange(ref _sendUntil, 0);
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
    private readonly Lock _lock = new();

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

        if (string.IsNullOrEmpty(value))
        {
            return;
        }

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
