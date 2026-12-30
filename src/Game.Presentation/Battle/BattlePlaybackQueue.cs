using Game.Core.Model;

namespace Game.Presentation.Battle;

/// <summary>One queue per battle. Reserve units before playback and release them on completion.
/// Play may prepare immediately, but must await contact before applying hits or movement.</summary>
public interface IBattlePlaybackQueue
{
    double TurnDelaySeconds(long ticks);
    bool IsBusy(string id);
    void Schedule(string actor, IEnumerable<string> targets, IEnumerable<GridPosition> cells,
        Func<Task, Task> play, CancellationToken token);
    Task WaitForTurnAsync(string actor);
    Task DrainAsync();
}

/// <summary>Single battle, single presentation thread. Commands have already resolved in gauge order.</summary>
public sealed class BattlePlaybackQueue : IBattlePlaybackQueue
{
    private sealed record Entry(string Actor, HashSet<string> Units, HashSet<GridPosition> Cells, Task Completion);
    private readonly List<Entry> _entries = [];
    private const int MaxPending = 8;

    public static double Spacing(long ticks) => Math.Clamp(ticks * .014, .055, .32);

    public double TurnDelaySeconds(long ticks) => Spacing(ticks);

    public bool IsBusy(string id)
    {
        foreach (var entry in _entries)
            if (!entry.Completion.IsCompleted && entry.Units.Contains(id)) return true;
        return false;
    }

    // Reserve the complete footprint before starting. A second attacker can prepare
    // while the first finishes, but cannot hit the same target out of order.
    public void Schedule(string actor, IEnumerable<string> targets, IEnumerable<GridPosition> cells,
        Func<Task, Task> play, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var units = targets.Append(actor).ToHashSet(StringComparer.Ordinal);
        var footprint = cells.ToHashSet();
        var conflicts = _entries.Where(e => e.Units.Overlaps(units) || e.Cells.Overlaps(footprint)).ToArray();
        var ready = Task.WhenAll(conflicts.Where(e => e.Units.Contains(actor)).Select(e => e.Completion));
        var contact = Task.WhenAll(conflicts.Select(e => e.Completion));
        var finished = new TaskCompletionSource();
        _entries.Add(new(actor, units, footprint, finished.Task));
        _ = RunAsync();

        async Task RunAsync()
        {
            try
            {
                await ready.WaitAsync(token);
                token.ThrowIfCancellationRequested();
                await play(contact).WaitAsync(token);
                finished.SetResult();
            }
            catch (OperationCanceledException ex) { finished.SetCanceled(ex.CancellationToken); }
            catch (Exception ex) { finished.SetException(ex); }
        }
    }

    public async Task WaitForTurnAsync(string actor)
    {
        // The next turn may submit both a move and a main action. Never let an
        // actor start another turn while its previous command is still on screen.
        await Task.WhenAll(_entries.Where(e => e.Actor == actor).Select(e => e.Completion));
        while (true)
        {
            for (var i = _entries.Count - 1; i >= 0; i--)
            {
                var entry = _entries[i];
                if (!entry.Completion.IsCompleted) continue;
                await entry.Completion;
                _entries.RemoveAt(i);
            }
            if (_entries.Count <= MaxPending - 2) return;
            await Task.WhenAny(_entries.Select(e => e.Completion));
        }
    }

    public async Task DrainAsync()
    {
        await Task.WhenAll(_entries.Select(e => e.Completion));
        _entries.Clear();
    }
}
