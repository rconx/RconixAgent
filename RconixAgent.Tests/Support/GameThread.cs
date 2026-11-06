using System.Collections.Concurrent;

namespace RconixAgent.Tests.Support;

/// <summary>
/// Stands in for the main game thread, as Server.NextWorldUpdate does on a server: posted work runs on the next world
/// update, which a test either runs itself or lets a background thread run continuously.
/// </summary>
internal sealed class GameThread : IDisposable
{
    [ThreadStatic]
    private static GameThread? _current;

    private readonly ConcurrentQueue<Action> _pending = new();
    private readonly CancellationTokenSource _stopping = new();
    private Thread? _worldUpdates;
    private Exception? _failure;

    public int PendingCount => _pending.Count;

    /// <summary>
    /// True while called from work posted to this game thread.
    /// </summary>
    public bool IsCurrent => _current == this;

    public void Post(Action action) => _pending.Enqueue(action);

    /// <summary>
    /// Runs the work posted before this world update; work it posts itself runs on the next one.
    /// </summary>
    public void RunWorldUpdate()
    {
        int count = _pending.Count;
        _current = this;
        try
        {
            for (int i = 0; i < count && _pending.TryDequeue(out Action? action); i++)
            {
                action();
            }
        }
        finally
        {
            _current = null;
        }
    }

    /// <summary>
    /// Runs world updates until the task completes, as on a running server, and returns its result.
    /// </summary>
    public async Task<T> RunUntilAsync<T>(Task<T> task)
    {
        await RunUntilAsync(() => task.IsCompleted);
        return await task;
    }

    /// <summary>
    /// Runs world updates until the task completes, as on a running server.
    /// </summary>
    public async Task RunUntilAsync(Task task)
    {
        await RunUntilAsync(() => task.IsCompleted);
        await task;
    }

    /// <summary>
    /// Runs world updates until the condition, which they or another thread make true, holds.
    /// </summary>
    public async Task RunUntilAsync(Func<bool> condition)
    {
        using CancellationTokenSource timeout = new(AgentServer.Timeout);
        while (true)
        {
            RunWorldUpdate();
            if (condition())
            {
                return;
            }
            await Task.Delay(5, timeout.Token);
        }
    }

    /// <summary>
    /// Runs world updates on a background thread until disposed, as on a running server.
    /// </summary>
    public void StartWorldUpdates()
    {
        _worldUpdates = new Thread(() =>
        {
            while (!_stopping.IsCancellationRequested)
            {
                try
                {
                    RunWorldUpdate();
                }
                catch (Exception ex)
                {
                    _failure ??= ex;
                }
                Thread.Sleep(5);
            }
        })
        { IsBackground = true, Name = "Game thread" };
        _worldUpdates.Start();
    }

    public void Dispose()
    {
        _stopping.Cancel();
        _worldUpdates?.Join();
        _stopping.Dispose();
        if (_failure != null)
        {
            throw new InvalidOperationException("Work posted to the game thread failed", _failure);
        }
    }
}
