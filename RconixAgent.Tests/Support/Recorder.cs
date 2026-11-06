using System.Threading.Channels;

namespace RconixAgent.Tests.Support;

/// <summary>
/// Records values passed to a callback, possibly from another thread, so that a test can wait for them in order.
/// </summary>
internal sealed class Recorder<T>
{
    private readonly Channel<T> _values = Channel.CreateUnbounded<T>();
    private int _count;

    public int Count => Volatile.Read(ref _count);

    public void Record(T value)
    {
        Interlocked.Increment(ref _count);
        _values.Writer.TryWrite(value);
    }

    public async Task<T> NextAsync() => await _values.Reader.ReadAsync().AsTask().WaitAsync(AgentServer.Timeout);
}

/// <summary>
/// Records the occurrences of an event.
/// </summary>
internal sealed class EventRecorder
{
    private readonly Recorder<EventArgs> _recorder = new();

    public int Count => _recorder.Count;

    public void Handler(object? sender, EventArgs e) => _recorder.Record(e);

    public Task NextAsync() => _recorder.NextAsync();
}
