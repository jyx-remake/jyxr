using Game.Application;
using Godot;

namespace Game.Godot.UI.Battle;

/// <summary>Exactly one battle per screen. All borrowed services and signals expire together.</summary>
internal sealed class BattleRuntimeScope : IDisposable
{
    private readonly BattleScreen _owner;
    private readonly GameSession _session = Game.Session;
    private readonly CancellationTokenSource _stop = new();
    private readonly Stack<IDisposable> _owned = new();
    private readonly Func<bool> _sameState;
    private bool _closed;

    public BattleRuntimeScope(BattleScreen owner)
    {
        _owner = owner;
        var original = _session.State;
        _sameState = () => ReferenceEquals(_session, Game.Session) && ReferenceEquals(original, _session.State);
        Token = _stop.Token;
    }

    public Guid Id { get; } = Guid.NewGuid();
    public CancellationToken Token { get; }
    public bool IsCurrent() => !_closed && !Token.IsCancellationRequested && _sameState() &&
        GodotObject.IsInstanceValid(_owner) && _owner.IsInsideTree() && !_owner.IsQueuedForDeletion();

    public void Check()
    {
        if (!IsCurrent()) throw new OperationCanceledException(Token);
    }

    public T Own<T>(T value) where T : class
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value is IDisposable resource) _owned.Push(resource);
        return value;
    }

    public async Task AwaitAsync(Task animation)
    {
        Check();
        try { await animation.WaitAsync(TimeSpan.FromSeconds(120), Token); }
        catch (TimeoutException)
        {
            Cancel();
            throw;
        }
        Check();
    }

    public void Cancel()
    {
        if (!Token.IsCancellationRequested) Protect(_stop.Cancel);
    }

    public static void Protect(Action action)
    {
        try { action(); }
        catch (Exception error) { Game.Logger.Error($"Battle cleanup failed in {action.Method.DeclaringType}.", error); }
    }

    public void Dispose()
    {
        if (_closed) return;
        _closed = true;
        Cancel();
        while (_owned.TryPop(out var resource)) Protect(resource.Dispose);
        _stop.Dispose();
    }
}
