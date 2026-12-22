using Game.Core.Model;

namespace Game.Core.Battle.SpecialSkills;

public sealed record HuatuoRebornHealingBattleEffectParameters;

public sealed class HuatuoRebornHealingBattleEffectHandler
    : CustomAbilityBattleEffectHandler<HuatuoRebornHealingBattleEffectParameters>
{
    public override void Execute(
        IBattleAbilityEffectContext context,
        HuatuoRebornHealingBattleEffectParameters parameters)
    {
        var healerStatTotal = context.Source.GetStat(StatType.Gengu) + context.Source.GetStat(StatType.Fuyuan);
        foreach (var target in context.Targets)
        {
            var statHealing = healerStatTotal * Lerp(5d, 15d, context.Random.NextDouble());
            var maximumHpHealing = target.MaxHp * Lerp(0.1d, 0.3d, context.Random.NextDouble());
            context.ApplyHpRecovery(target, (int)(statHealing + maximumHpHealing));
        }
    }

    public override int? EstimateHealing(BattleUnit source, BattleUnit target, HuatuoRebornHealingBattleEffectParameters parameters) =>
        (int)((source.GetStat(StatType.Gengu) + source.GetStat(StatType.Fuyuan)) * 10 + target.MaxHp * .2);

    private static double Lerp(double minimum, double maximum, double amount) =>
        minimum + (maximum - minimum) * amount;
}
