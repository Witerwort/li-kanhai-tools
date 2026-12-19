namespace LiKanhaiTools;

// Callbacks resume on the caller's synchronization context so that the final
// selection check and dispatch occur together on the owning UI thread.
internal sealed class CommandQueue(int maxWaiting = int.MaxValue - 1)
{
    private readonly SemaphoreSlim _slot = new(1, 1);
    private readonly object _sync = new();
    private readonly TaskCompletionSource _drained = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _pending;
    private bool _closed;

    public enum Outcome { Completed, Full, Stale, Closed }

    public async Task<Outcome> RunAsync(Func<bool> current, Func<Task> execute)
    {
        lock (_sync)
        {
            if (_closed) return Outcome.Closed;
            if (_pending > maxWaiting) return Outcome.Full;
            _pending++;
        }
        await _slot.WaitAsync();
        try
        {
            lock (_sync)
                if (_closed) return Outcome.Closed;
            if (!current()) return Outcome.Stale;
            await execute();
            return Outcome.Completed;
        }
        finally
        {
            _slot.Release();
            lock (_sync)
            {
                _pending--;
                if (_closed && _pending == 0) _drained.TrySetResult();
            }
        }
    }

    public Task StopAsync()
    {
        lock (_sync)
        {
            _closed = true;
            if (_pending == 0) _drained.TrySetResult();
            return _drained.Task;
        }
    }
}
