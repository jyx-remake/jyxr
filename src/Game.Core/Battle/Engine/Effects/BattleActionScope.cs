using Game.Core.Affix;

namespace Game.Core.Battle;

public enum BattleOperation { Variable, Currency, Resource, Status, Position, Cooldown, Summon, Cast }
public readonly record struct BattleActionRequest(BattleOperation Operation, HookTiming? Timing,
    string Source, string? Target, BattleExecutionScope Scope);
public delegate bool BattleActionPolicy(BattleActionRequest request);

/// <summary>Both ability and hook operations must belong to the live invocation and board.</summary>
public sealed class BattleActionScope
{
    public static bool Allow(BattleActionRequest request) => true;
    private readonly BattleState _state;
    private readonly BattleUnit _source;
    private readonly HookTiming? _timing;
    internal BattleExecutionScope Scope { get; }

    internal BattleActionScope(BattleState state, BattleUnit source, HookTiming? timing = null)
    {
        _state = state;
        _source = source;
        _timing = timing;
        Scope = state.CurrentExecutionScope ?? throw new InvalidOperationException("Missing battle effect scope.");
    }

    internal BattleState Active => ReferenceEquals(Scope, _state.CurrentExecutionScope)
        ? _state : throw new InvalidOperationException("Effect scope has expired.");

    internal BattleState Require(BattleOperation operation, BattleUnit? target = null)
    {
        var state = Active;
        if (target != null && !state.Units.Contains(target))
            throw new InvalidOperationException("Unit belongs to another battle.");
        if (!state.ActionPolicy(new(operation, _timing, _source.Id, target?.Id, Scope)))
            throw new InvalidOperationException($"Battle operation '{operation}' denied for '{Scope.RuleSource}'.");
        return state;
    }
}
