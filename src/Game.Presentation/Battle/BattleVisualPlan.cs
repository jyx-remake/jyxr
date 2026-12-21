using Game.Core.Battle;
using Game.Core.Definitions.Skills;
using Game.Core.Model;

namespace Game.Presentation.Battle;

public sealed record BattleVisualPlan(
    string CasterId,
    GridPosition Origin,
    GridPosition Aim,
    BattlePresentationDefinition Style,
    IReadOnlyList<GridPosition> Impacts)
{
    public static BattleVisualPlan Create(
        string casterId, GridPosition origin, GridPosition aim, BattleActionResult action,
        IReadOnlyDictionary<string, GridPosition> displayedPositions,
        BattlePresentationDefinition? defaults, bool enabled)
    {
        var style = enabled
            ? (defaults ?? BattlePresentationDefinition.None).Overlay(action.SkillCast?.Presentation)
            : BattlePresentationDefinition.None;
        IReadOnlyList<GridPosition> impacts = style.ImpactMode switch
        {
            BattleImpactMode.Caster => [origin],
            BattleImpactMode.Center => [aim],
            BattleImpactMode.Targets => action.AffectedUnitIds.Where(displayedPositions.ContainsKey)
                .Select(id => displayedPositions[id]).Distinct().ToArray(),
            _ => action.ImpactedPositions
        };
        return new(casterId, origin, aim, style, impacts);
    }

    public AttackMotion? Attack
    {
        get
        {
            var distance = Origin.ManhattanDistanceTo(Aim);
            if (distance == 0 || Style.Attack is not { } motion) return null;
            return distance == 1 ? motion : new(motion.Windup / distance, motion.Lunge / distance);
        }
    }

    public HitMotion? HitFor(BattleFact fact)
    {
        if (fact.Kind != BattleFactKind.Damaged || fact.UnitId == CasterId ||
            fact.Damage is not { Amount: > 0 } damage || damage.SourceUnitId != CasterId)
            return null;
        return damage.IsCritical ? Style.CriticalHit ?? Style.Hit : Style.Hit;
    }
}
