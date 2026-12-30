using System.Collections.Concurrent;

namespace Game.Application;

/// <summary>Single owner on the game thread. Write actions must only capture detached save data.</summary>
public sealed class AutoSaveWriter
{
    private readonly ConcurrentQueue<(string Reason, Exception? Error)> _results = new();
    private Task _tail = Task.CompletedTask;
    private (string Reason, Action Write)? _entrance;

    public void Schedule(string reason, Action write, bool entrance, bool noRegret)
    {
        // An ordinary interaction that completes before the next tick only needs its final save.
        // Never collapse two entrances, or defer a mandatory no-regret checkpoint.
        if (entrance || noRegret) DispatchEntrance();
        if (entrance && !noRegret)
        {
            _entrance = (reason, write);
            return;
        }

        _entrance = null;
        Enqueue(reason, write);
    }

    public void DispatchEntrance()
    {
        if (_entrance is not { } pending) return;
        _entrance = null;
        Enqueue(pending.Reason, pending.Write);
    }

    private void Enqueue(string reason, Action write)
    {
        _tail = _tail.ContinueWith(_ =>
        {
            try
            {
                write();
                _results.Enqueue((reason, null));
            }
            catch (Exception error)
            {
                _results.Enqueue((reason, error));
            }
        }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
    }

    public void Flush()
    {
        DispatchEntrance();
        _tail.GetAwaiter().GetResult();
    }

    public bool TryTakeResult(out (string Reason, Exception? Error) result) => _results.TryDequeue(out result);
}
