namespace RconixAgent.Game;

public static class GameServerExtensions
{
    /// <summary>
    /// Runs the function on the main game thread and returns its result, or its exception, to the caller.
    /// Continuations run off the game thread, so only the function itself takes game thread time.
    /// Work cancelled before the game thread runs it is not run at all.
    /// </summary>
    public static Task<T> RunOnGameThreadAsync<T>(this IGameServer game, Func<T> function,
        CancellationToken cancellationToken = default)
    {
        TaskCompletionSource<T> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        game.RunOnGameThread(() =>
        {
            if (cancellationToken.IsCancellationRequested)
            {
                completion.SetCanceled(cancellationToken);
                return;
            }

            try
            {
                completion.SetResult(function());
            }
            catch (Exception ex)
            {
                completion.SetException(ex);
            }
        });
        return completion.Task.WaitAsync(cancellationToken);
    }

    /// <inheritdoc cref="RunOnGameThreadAsync{T}(IGameServer, Func{T}, CancellationToken)"/>
    public static Task RunOnGameThreadAsync(this IGameServer game, Action action, CancellationToken cancellationToken = default) =>
        game.RunOnGameThreadAsync(() =>
        {
            action();
            return true;
        }, cancellationToken);
}
