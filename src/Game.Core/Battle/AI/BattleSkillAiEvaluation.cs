namespace Game.Core.Battle;

public sealed record BattleSkillAiEvaluation(
    int EnemyDamage,
    int AllyDamage,
    int EnemyKills,
    int AllyKills,
    int EnemyHitCount,
    double DamageShare = 0,
    double FriendlyShare = 0,
    double Control = 0,
    double Support = 0,
    double Harm = 0,
    double WoundedTarget = 0)
{
    internal static BattleSkillAiEvaluation Empty { get; } = new(0, 0, 0, 0, 0);

    internal BattleSkillAiEvaluation Benefit(bool enemy, double benefit)
    {
        if (benefit == 0) return this;
        if ((enemy && benefit > 0) || (!enemy && benefit < 0))
            return this with { Harm = Harm + Math.Abs(benefit) };
        return enemy ? this with { Control = Control - benefit } : this with { Support = Support + benefit };
    }

    internal BattleSkillAiEvaluation WithBuffs(BattleSkillAiContext context)
    {
        var result = this;
        foreach (var buff in context.Skill.Buffs)
        {
            if (buff.Buff.IsDebuff)
            {
                foreach (var target in context.Targets)
                    if (!target.HasBuff(buff.Id))
                        result = result.Benefit(context.State.AreEnemies(context.Source, target),
                            -BattleSkillBuffChanceResolver.Resolve(buff, context.Source, target));
            }
            else if (context.Targets.Count > 0 && !context.Source.HasBuff(buff.Id))
            {
                var chance = BattleSkillBuffChanceResolver.Resolve(buff, context.Source, context.Targets[0]);
                result = result.Benefit(false, 1 - Math.Pow(1 - chance, context.Targets.Count));
            }
        }
        return result;
    }

    internal BattleSkillAiEvaluation Hit(BattleUnit target, bool enemy, int damage)
    {
        if (damage <= 0) return this;
        var share = (double)Math.Min(target.Hp, damage) / target.MaxHp;
        var kill = damage >= target.Hp ? 1 : 0;
        return enemy
            ? this with
            {
                EnemyDamage = EnemyDamage + damage, EnemyKills = EnemyKills + kill,
                EnemyHitCount = EnemyHitCount + 1, DamageShare = DamageShare + share,
                WoundedTarget = Math.Max(WoundedTarget, 1d - (double)target.Hp / target.MaxHp)
            }
            : this with
            {
                AllyDamage = AllyDamage + damage, AllyKills = AllyKills + kill,
                FriendlyShare = FriendlyShare + share
            };
    }
}
