namespace DoomLauncher.WinUI.Services;

// Unlike percentage notifications, entering the commit phase is acknowledged by the
// UI before the worker crosses its last cancellation point.
internal sealed class OperationProgress<T>(IProgress<T> progress, Action onCommit) : IProgress<T>
{
    private readonly Action committing = onCommit;
    private readonly SynchronizationContext? owner = SynchronizationContext.Current;

    public void Report(T value) => progress.Report(value);

    internal static async Task BeforeCommitAsync(IProgress<T>? progress, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (progress is OperationProgress<T> operation)
        {
            if (operation.owner is null || operation.owner == SynchronizationContext.Current)
                operation.committing();
            else
            {
                var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                operation.owner.Post(_ =>
                {
                    try { operation.committing(); ready.TrySetResult(); }
                    catch (Exception e) { ready.TrySetException(e); }
                }, null);
                await ready.Task.WaitAsync(token).ConfigureAwait(false);
            }
        }
        token.ThrowIfCancellationRequested();
    }
}
