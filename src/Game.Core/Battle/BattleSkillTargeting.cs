using Game.Core.Affix;
using Game.Core.Definitions.Skills;
using Game.Core.Model;
using Game.Core.Model.Skills;

namespace Game.Core.Battle;

public static class BattleSkillTargeting
{
    public static int ResolveEffectiveCastSize(BattleUnit source, SkillInstance skill)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(skill);

        var castSize = source.GetSkillTargetingValue(
            skill.SourceSkillId,
            SkillTargetingField.CastSize,
            skill.CastSize);
        var value = ApplyBlindPenalty(source, castSize);
        return (int)(source.Rules?.Resolve(BattleRuleValue.CastRange, value, 64, source,
            contentId: skill.Id, skill: skill) ?? value);
    }

    public static int ResolveEffectiveImpactSize(BattleUnit source, SkillInstance skill)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(skill);

        var impactSize = source.GetSkillTargetingValue(
            skill.SourceSkillId,
            SkillTargetingField.ImpactSize,
            skill.ImpactSize);
        return (int)source.Adjust(BattleRuleValue.ImpactRange, ApplyBlindPenalty(source, impactSize), 64, contentId: skill.Id);
    }

    public static IReadOnlyList<BattleUnit> ResolveEffectiveTargets(
        BattleState state,
        BattleUnit source,
        SkillInstance skill,
        IReadOnlySet<GridPosition> impactedPositions)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(skill);
        ArgumentNullException.ThrowIfNull(impactedPositions);

        return state.Units
            .Where(targetUnit => targetUnit.IsAlive && impactedPositions.Contains(targetUnit.Position))
            .Where(targetUnit =>
                !string.Equals(targetUnit.Id, source.Id, StringComparison.Ordinal) ||
                skill.CanImpactSelf)
            .Where(targetUnit => ShouldIncludeTarget(state, source, targetUnit, skill))
            .ToList();
    }

    private static bool ShouldIncludeTarget(
        BattleState state,
        BattleUnit source,
        BattleUnit target,
        SkillInstance skill)
    {
        if (skill is LegendSkillInstance)
        {
            return state.AreEnemies(source, target);
        }

        var isOffensive = skill is ExternalSkillInstance or FormSkillInstance ||
                          skill is SpecialSkillInstance
                          {
                              Definition.Intent: SpecialSkillIntent.Offensive
                          };
        if (!isOffensive || state.AreEnemies(source, target))
        {
            return true;
        }

        return state.RuleSettings.Difficulty != GameDifficulty.Normal &&
               !source.HasTrait(TraitId.AvoidFriendlyFire);
    }

    public static IReadOnlySet<GridPosition> LegalTargets(BattleState state, BattleUnit source,
        SkillInstance skill, GridPosition origin, int castSize, int impactSize, out BattleUnit? required)
    {
        var targets = EnumerateCastTargets(origin, castSize, skill.CanCastAtSelf, state.Grid);
        required = null;
        if (state.TargetPolicy == null || skill is SpecialSkillInstance { Definition.Intent: SpecialSkillIntent.Support }
            || skill.Power <= 0 && skill is not SpecialSkillInstance) return targets;
        var focus = state.TargetPolicy.RequiredTarget(state, source, origin);
        if (focus == null || !focus.IsAlive || !state.AreEnemies(source, focus)) return targets;
        var valid = targets.Where(cell => BattleEngine.GetImpactPositions(origin, cell, skill.ImpactType, impactSize)
            .Contains(focus.Position)).ToHashSet();
        if (valid.Count == 0) return targets;
        required = focus;
        return valid;
    }

    public static IReadOnlySet<GridPosition> EnumerateCastTargets(
        GridPosition sourcePosition,
        int castSize,
        bool canCastAtSelf,
        BattleGrid grid)
    {
        ArgumentNullException.ThrowIfNull(grid);

        var targets = new HashSet<GridPosition>();
        for (var y = sourcePosition.Y - castSize; y <= sourcePosition.Y + castSize; y++)
        {
            for (var x = sourcePosition.X - castSize; x <= sourcePosition.X + castSize; x++)
            {
                var position = new GridPosition(x, y);
                if (CanCastAt(sourcePosition, position, castSize, canCastAtSelf, grid))
                {
                    targets.Add(position);
                }
            }
        }

        return targets;
    }

    public static bool CanCastAt(
        GridPosition sourcePosition,
        GridPosition targetPosition,
        int castSize,
        bool canCastAtSelf,
        BattleGrid grid)
    {
        ArgumentNullException.ThrowIfNull(grid);
        return grid.IsWalkable(targetPosition) &&
               sourcePosition.ManhattanDistanceTo(targetPosition) <= castSize &&
               (sourcePosition != targetPosition || canCastAtSelf);
    }

    private static int ApplyBlindPenalty(BattleUnit source, int originalSize)
    {
        if (originalSize <= 0 ||
            source.HasTrait(TraitId.MindEye) ||
            source.TryGetBuff(BattleContentIds.Blind) is not { } blind)
        {
            return originalSize;
        }

        var penalty = (int)(blind.Level * 1.5d);
        return Math.Max(1, originalSize - penalty);
    }

}
