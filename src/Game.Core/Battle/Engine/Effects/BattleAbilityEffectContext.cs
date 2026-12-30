using Game.Core.Abstractions;
using Game.Core.Model;
using Game.Core.Model.Skills;

namespace Game.Core.Battle;

internal sealed class BattleAbilityEffectContext(
    BattleEngine engine,
    BattleState state,
    BattleUnit source,
    IReadOnlyList<BattleUnit> targets,
    GridPosition aim,
    SkillInstance skill,
    IRandomService random) : IBattleAbilityEffectContext
{
    private readonly BattleActionScope _actions = new(state, source);
    public GridPosition Aim { get; } = aim;
    public BattleSummons Summons { get; } = new(state, source);

    public BattleUnit Source { get; } = source;

    public SkillInstance Skill { get; } = skill;

    public IReadOnlyList<BattleUnit> Targets { get; } = targets;

    public IRandomService Random { get; } = random;

    public BattleExecutionScope? ExecutionScope => _actions.Scope;

    public bool IsCellAvailable(GridPosition position, BattleUnit movingUnit) =>
        _actions.Active.Grid.IsWalkable(position) && !_actions.Active.IsOccupied(position, movingUnit.Id);

    public bool TryRelocate(BattleUnit target, GridPosition destination) =>
        engine.TryRelocateByEffect(_actions.Require(BattleOperation.Position, target), target, destination);

    public bool ApplyBuff(BattleUnit target, string buffId, int level, int duration) =>
        engine.ApplyBuffByEffect(_actions.Require(BattleOperation.Status, target), Source, target, buffId, level, duration);

    public int ApplyHpRecovery(BattleUnit target, int amount) =>
        engine.ApplyDirectHpRecovery(_actions.Require(BattleOperation.Resource, target), Source, target, amount);

    public int ApplyDirectDamage(BattleUnit target, int amount, string? detail = null) =>
        engine.ApplyDirectDamage(_actions.Require(BattleOperation.Resource, target), Source, target, amount, detail: detail);
}
