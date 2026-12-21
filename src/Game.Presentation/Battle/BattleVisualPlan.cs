using Game.Core.Battle;
using Game.Core.Definitions.Skills;
using Game.Core.Model;

namespace Game.Presentation.Battle;

public sealed record HitMotion(float Recoil, float Flash, double Seconds);
public sealed record AttackMotion(float Windup, float Lunge);

public sealed record BattleVisualPlan(
    string CasterId,
    GridPosition Origin,
    GridPosition Aim,
    AttackMotion? Attack,
    HitMotion? Hit,
    HitMotion? CriticalHit,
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
        var distance = origin.ManhattanDistanceTo(aim);
        var attack = distance > 0 && style.Attack is { } motion && (motion.Windup > 0 || motion.Lunge > 0)
            ? new AttackMotion((motion.Windup ?? 0) / distance, (motion.Lunge ?? 0) / distance)
            : null;
        // A critical field falls back to the final normal hit only if no layer specified it.
        var critical = style.Hit?.Overlay(style.CriticalHit) ?? style.CriticalHit;
        return new(casterId, origin, aim, attack, ResolveHit(style.Hit), ResolveHit(critical), impacts);
    }

    private static HitMotion? ResolveHit(HitMotionDefinition? motion) =>
        motion is not null && (motion.Recoil > 0 || motion.Flash > 0)
            ? new(motion.Recoil ?? 0, motion.Flash ?? 0, motion.Seconds ?? 0.16)
            : null;

    public HitMotion? HitFor(BattleFact fact)
    {
        if (fact.Kind != BattleFactKind.Damaged || fact.UnitId == CasterId ||
            fact.Damage is not { Amount: > 0 } damage || damage.SourceUnitId != CasterId)
            return null;
        return damage.IsCritical ? CriticalHit : Hit;
    }
}
