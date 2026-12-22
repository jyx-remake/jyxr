using Game.Core.Model.Skills;

namespace Game.Core.Battle;

public sealed class SpecialSkillAiScorer : IBattleSkillAiScorer
{
    public bool CanScore(SkillInstance skill) => skill is SpecialSkillInstance;

    public BattleSkillAiEvaluation Score(BattleSkillAiContext context)
    {
        var skill = (SpecialSkillInstance)context.Skill;
        var source = context.Source;
        var result = BattleSkillAiEvaluation.Empty;
        foreach (var effect in skill.Definition.Effects ?? [])
        {
            if (effect is not ITargetedBattleEffectDefinition targeted) continue;
            var targets = BattleUnitSelectorResolver.Resolve(context.State, source, source,
                context.Targets, targeted.Target, context.MoveDestination);
            foreach (var target in targets)
            {
                var enemy = context.State.AreEnemies(source, target);
                if (effect is CustomAbilityBattleEffectDefinition ability &&
                    ability.EstimateAbilityDamage(new BattleAbilityDamageEstimateContext(
                        context.State, source, target, skill, context.MoveDestination)) is { } damage)
                {
                    result = result.Hit(target, enemy, damage);
                    continue;
                }

                // Signed benefit to the recipient. Healing an enemy or cleansing it is harmful.
                var benefit = effect switch
                {
                    ApplyBuffBattleEffectDefinition b when BattleProtection.IsEscort(skill) =>
                        !target.HasBuff(b.BuffId) && source.Hp > source.MaxHp * .35
                            ? (1 - (double)target.Hp / target.MaxHp) * 2 * b.Chance / 100d : 0,
                    ApplyBuffBattleEffectDefinition b when !target.HasBuff(b.BuffId) =>
                        (b.Buff.IsDebuff ? -1 : 1) * b.Chance / 100d,
                    RemoveBuffBattleEffectDefinition b when target.HasBuff(b.BuffId) =>
                        b.Buff.IsDebuff ? 1 : -1,
                    RemoveNegativeBuffsBattleEffectDefinition => target.ActiveBuffs.Count(b => b.Definition.IsDebuff),
                    RemovePositiveBuffsBattleEffectDefinition => -target.ActiveBuffs.Count(b => !b.Definition.IsDebuff),
                    AddRageBattleEffectDefinition r => Math.Clamp(r.Value, -target.Rage, BattleUnit.MaxRage - target.Rage) / 2d,
                    SetRageBattleEffectDefinition r => (r.Value - target.Rage) / 2d,
                    AddActionGaugeBattleEffectDefinition g => Math.Max(-target.ActionGauge, g.Value) / 100d,
                    SetActionGaugeBattleEffectDefinition g => (g.Value - target.ActionGauge) / 100d,
                    AddHpBattleEffectDefinition hp => Healing(source, target, hp.Value),
                    AddMpBattleEffectDefinition mp => Math.Min(target.MaxMp - target.Mp, mp.Value) / (double)Math.Max(1, target.MaxMp),
                    CustomAbilityBattleEffectDefinition custom =>
                        Healing(source, target, custom.Invocation.EstimateAbilityHealing?.Invoke(source, target) ?? 0),
                    _ => 0d
                };
                result = result.Benefit(enemy, benefit);
            }
        }
        return result;
    }

    private static double Healing(BattleUnit source, BattleUnit target, double amount)
    {
        var missing = 1d - (double)target.Hp / target.MaxHp;
        // A healer can keep an ally attacking. Self-healing instead consumes the attack it saves.
        var urgency = source == target ? missing : 1 + 2 * missing;
        return Math.Min(missing, amount / target.MaxHp) * urgency;
    }
}
