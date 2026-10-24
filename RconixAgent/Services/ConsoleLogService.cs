using System.Buffers.Binary;
using System.Text;
using System.Threading.Channels;
using CounterStrikeSharp.API.Core;
using Microsoft.Extensions.Logging;
using RconixAgent.Config;
using RconixAgent.Protocol;

namespace RconixAgent.Services;

public sealed class ConsoleLogService : IDisposable
{
    private readonly AgentWebSocketClient? _wsClient;
    private readonly NativeConsoleLogListener? _listener;
    private readonly ILogger _logger;
    private readonly TimeProvider _timeProvider;
    private readonly Func<byte[], CancellationToken, ValueTask> _send;
    private readonly bool _enabled;
    private readonly Channel<QueuedLog> _logs = Channel.CreateBounded<QueuedLog>(new BoundedChannelOptions(256)
    {
        FullMode = BoundedChannelFullMode.DropOldest,
        SingleReader = true
    });
    private readonly CancellationTokenSource _cts = new();
    private long _sendUntil;
    private long _generation;
    private int _disposed;

    public ConsoleLogService(AgentWebSocketClient wsClient, ILogger logger, AgentConfig config, string gameDirectory)
        : this(config, logger, TimeProvider.System,
            (payload, token) => wsClient.SendBinaryAsync(MessageType.ConsoleLog, payload, token))
    {
        _wsClient = wsClient;
        _wsClient.Disconnected += OnDisconnected;
        if (_enabled)
        {
            try
            {
                string path = Path.Join(gameDirectory, Constants.RootBinaryPath,
                    $"{Constants.ModulePrefix}tier0{Constants.ModuleSuffix}");
                _listener = NativeConsoleLogListener.Attach(path, EnqueueLog, () => IsStreaming);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to attach the native console logging listener");
            }
        }
    }

    internal ConsoleLogService(AgentConfig config, ILogger logger, TimeProvider timeProvider,
        Func<byte[], CancellationToken, ValueTask> send)
    {
        _logger = logger;
        _timeProvider = timeProvider;
        _send = send;
        _enabled = config.SendConsoleLogs;
        if (_enabled)
        {
            _ = ProcessLogsAsync(_cts.Token);
        }
    }

    public void RequestStreaming(int duration)
    {
        if (!_enabled || Volatile.Read(ref _disposed) != 0 || duration <= 0)
        {
            return;
        }
        if (!IsStreaming)
        {
            Interlocked.Increment(ref _generation);
        }
        Interlocked.Exchange(ref _sendUntil, _timeProvider.GetTimestamp() + duration * _timeProvider.TimestampFrequency);
    }

    internal bool IsStreaming
    {
        get
        {
            long until = Interlocked.Read(ref _sendUntil);
            return Volatile.Read(ref _disposed) == 0 && until != 0 && _timeProvider.GetTimestamp() - until < 0;
        }
    }

    private void OnDisconnected(object? sender, EventArgs args) => StopStreaming();

    internal void StopStreaming()
    {
        Interlocked.Increment(ref _generation);
        Interlocked.Exchange(ref _sendUntil, 0);
    }

    internal static byte[] EncodeLog(ReadOnlySpan<char> message, long timestampSeconds)
    {
        byte[] bytes = new byte[4 + Encoding.UTF8.GetByteCount(message)];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, checked((uint)timestampSeconds));
        Encoding.UTF8.GetBytes(message, bytes.AsSpan(4));
        return bytes;
    }

    public void EnqueueLog(string message)
    {
        long generation = Interlocked.Read(ref _generation);
        if (!IsStreaming || string.IsNullOrEmpty(message))
        {
            return;
        }
        long timestamp = _timeProvider.GetUtcNow().ToUnixTimeSeconds();
        for (int offset = 0; offset < message.Length;)
        {
            int length = Math.Min(16_384, message.Length - offset);
            if (offset + length < message.Length && char.IsHighSurrogate(message[offset + length - 1]))
            {
                length--;
            }
            _logs.Writer.TryWrite(new QueuedLog(generation, EncodeLog(message.AsSpan(offset, length), timestamp)));
            offset += length;
        }
    }

    private async Task ProcessLogsAsync(CancellationToken token)
    {
        try
        {
            await foreach (QueuedLog log in _logs.Reader.ReadAllAsync(token).ConfigureAwait(false))
            {
                if (IsStreaming && log.Generation == Interlocked.Read(ref _generation))
                {
                    await _send(log.Payload, token).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Cancellation is the normal shutdown path.
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Console log streaming stopped unexpectedly");
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }
        _listener?.Dispose();
        if (_wsClient != null)
        {
            _wsClient.Disconnected -= OnDisconnected;
        }
        StopStreaming();
        _cts.Cancel();
        _logs.Writer.TryComplete();
        _cts.Dispose();
    }

    private readonly record struct QueuedLog(long Generation, byte[] Payload);
}
