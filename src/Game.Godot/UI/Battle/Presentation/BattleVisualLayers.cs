using Godot;
using Game.Core.Model;
using Game.Core.Battle;
using Game.Presentation.Battle;

namespace Game.Godot.UI.Battle;

/// <summary>Optional isolated preview, opened after package initialization without starting gameplay.</summary>
public interface IBattlePreview
{
    void Open(Control root, BattleBoardView board);
}

public sealed record BattleVisualCast(
    BattleUnit Actor, BattleSkillCastInfo Cast, BattleSkillPresentationPlan Plan,
    IReadOnlyList<GridPosition> Impacts, IReadOnlyList<BattleMessage> Messages);

/// <summary>One instance per battle. Layer callbacks add visuals without replacing the presenter.</summary>
public interface IBattleVisualLayer : IDisposable
{
    void Started() { }
    void UnitsCommitted(IReadOnlyList<BattleBoardUnitVisual> units) { }
    Task ProjectileAsync(BattleVisualCast cast) => Task.CompletedTask;
    Task ImpactAsync(BattleVisualCast cast) => Task.CompletedTask;
    void MessagePresented(BattleMessage message) { }
    void Ended(bool won) { }
    void AutomationChanged(BattleAutomation automation) { }
}

public sealed class BattleVisualLayers : IBattleGraphicsBackend
{
    private readonly List<(string Id, Func<BattleVisualPresenterContext, IBattleVisualLayer> Create)> _entries = [];

    public BattleVisualLayers Add(string id, Func<BattleVisualPresenterContext, IBattleVisualLayer> create)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(create);
        if (_entries.Any(entry => entry.Id == id)) throw new InvalidOperationException($"Duplicate visual layer '{id}'.");
        var next = new BattleVisualLayers();
        next._entries.AddRange(_entries);
        next._entries.Add((id, create));
        return next;
    }

    internal BattleLayerGroup Create(BattleVisualPresenterContext context, BattleRuntimeScope scope)
    {
        var layers = new List<IBattleVisualLayer>();
        foreach (var entry in _entries)
        {
            scope.Check();
            var layer = entry.Create(context) ?? throw new InvalidOperationException($"Null visual layer '{entry.Id}'.");
            layers.Add(scope.Own(layer));
        }
        return new(layers, scope);
    }
}

internal sealed class BattleLayerGroup(List<IBattleVisualLayer> layers, BattleRuntimeScope scope)
{
    public void Send(Action<IBattleVisualLayer> action)
    {
        foreach (var layer in layers)
        {
            scope.Check();
            action(layer);
        }
    }

    public Task Play(Func<IBattleVisualLayer, Task> play)
    {
        if (layers.Count == 0) return Task.CompletedTask;
        return Task.WhenAll(layers.Select(Run));

        async Task Run(IBattleVisualLayer layer)
        {
            scope.Check();
            await scope.AwaitAsync(play(layer));
        }
    }
}
