using System;
using System.Threading.Tasks;
using CounterStrikeSharp.API;

namespace RconixAgent.Services;

/// <summary>
/// Dispatches actions to the Counter-Strike 2 main game thread to ensure safe native API invocations.
/// </summary>
public static class ThreadDispatcher
{
    public static int MainThreadId { get; set; } = -1;
    public static string GameDirectory { get; set; } = string.Empty;

    public static bool IsMainThread => MainThreadId > 0 && Environment.CurrentManagedThreadId == MainThreadId;

    public static Task RunOnMainThreadAsync(Action action)
    {
        if (IsMainThread)
        {
            try
            {
                action();
                return Task.CompletedTask;
            }
            catch (Exception ex)
            {
                return Task.FromException(ex);
            }
        }

        var tcs = new TaskCompletionSource<bool>();
        Server.NextFrame(() =>
        {
            try
            {
                action();
                tcs.TrySetResult(true);
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
        });
        return tcs.Task;
    }

    public static Task<T> RunOnMainThreadAsync<T>(Func<T> func)
    {
        if (IsMainThread)
        {
            try
            {
                return Task.FromResult(func());
            }
            catch (Exception ex)
            {
                return Task.FromException<T>(ex);
            }
        }

        var tcs = new TaskCompletionSource<T>();
        Server.NextFrame(() =>
        {
            try
            {
                tcs.TrySetResult(func());
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
        });
        return tcs.Task;
    }
}
