using Game.Core.Model.Skills;

namespace Game.Core.Battle;

public sealed class DamageSkillAiScorer : IBattleSkillAiScorer
{
    private readonly BattleDamageEstimator _damageEstimator;

    public DamageSkillAiScorer(BattleDamageEstimator? damageEstimator = null)
    {
        _damageEstimator = damageEstimator ?? new BattleDamageEstimator();
    }

    public bool CanScore(SkillInstance skill)
    {
        ArgumentNullException.ThrowIfNull(skill);
        return skill is not SpecialSkillInstance && skill.Power > 0d;
    }

    public BattleSkillAiEvaluation Score(BattleSkillAiContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var result = BattleSkillAiEvaluation.Empty;
        var protection = context.Protection ?? new BattleProtection(context.State);
        foreach (var target in context.Targets)
        {
            var estimate = _damageEstimator.Estimate(context.Source, target, context.Skill, context.State.RuleSettings);
            var plan = protection.Plan(context.Source, target, context.Skill, context.Targets);
            int priorHits = result.EnemyHitCount;
            int damage = plan.Reduced(estimate.Damage);
            if (plan.Transfer is { } guard && plan.Portion(damage) > 0)
            {
                int portion = plan.Portion(damage);
                if (guard.Rule.Kind is Affix.ProtectionKind.Intercept or Affix.ProtectionKind.Escort)
                {
                    result = result.Hit(guard.Owner, true, (int)(portion * guard.Rule.Chance));
                    damage = (int)(damage * (1 - guard.Rule.Chance));
                }
                else
                {
                    result = result.Hit(guard.Owner, true, portion);
                    damage -= portion;
                }
            }
            result = result.Hit(target, estimate.IsEnemy, damage);
            // Splitting a hit across two health pools does not make this an area attack.
            if (result.EnemyHitCount > priorHits + 1)
                result = result with { EnemyHitCount = priorHits + 1 };
        }

        return result;
    }
}
