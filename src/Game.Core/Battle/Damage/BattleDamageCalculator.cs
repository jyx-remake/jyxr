using Game.Core.Engine;
using Game.Core.Abstractions;
using Game.Core.Affix;
using Game.Core.Model;
using Game.Core.Model.Character;
using Game.Core.Model.Skills;
using Game.Core;

namespace Game.Core.Battle;

public sealed class BattleDamageCalculator
{
    private readonly IRandomService _random;

    public BattleDamageCalculator(IRandomService? random = null)
    {
        _random = random ?? SharedRandomService.Instance;
    }

    public BattleDamageResult CalculateSkillDamage(BattleDamageContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        return CalculateSkillDamage(CreateSkillDamageContext(context));
    }

    private static IBattleFormula Formula(BattleUnit source) =>
        source.Rules?.Formula ?? StandardBattleFormula.Default;

    public BattleDamageCalculationContext CreateSkillDamageContext(BattleDamageContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var prepared = Formula(context.Source).Prepare(context);
        if (prepared.Source != context.Source || prepared.Target != context.Target || prepared.Skill != context.Skill)
            throw new InvalidOperationException("A formula cannot change the participants or skill.");
        return prepared;
    }

    public BattleDamageResult CalculateSkillDamage(BattleDamageCalculationContext context) => Resolve(context, _random);
    public BattleDamageResult EstimateSkillDamage(BattleDamageContext context) =>
        EstimateSkillDamage(CreateSkillDamageContext(context));
    public BattleDamageResult EstimateSkillDamage(BattleDamageCalculationContext context) => Resolve(context, null);

    private static BattleDamageResult Resolve(BattleDamageCalculationContext context, IRandomService? random)
    {
        ArgumentNullException.ThrowIfNull(context);
        var result = Formula(context.Source).Resolve(context, random);
        if (result.Amount < 0 || !(result.CriticalChance is >= 0 and <= 1) ||
            !(result.DefenceReduction is >= 0 and <= 1) || (random == null && result.IsCritical))
            throw new InvalidOperationException("Invalid battle formula result.");
        return result;
    }

    public static double CalculateDefenceReduction(double defence) =>
        0.9d - Math.Pow(0.9d, 0.02d * (defence + 50d));

}

/// <summary>Prepare runs before damage hooks. A null random source requests a deterministic estimate.</summary>
public interface IBattleFormula
{
    bool Evades(BattleDamageContext context, IRandomService random) =>
        Probability.RollChance(random, context.Source.Adjust(BattleRuleValue.Evasion,
            context.Target.GetStat(StatType.Evasion), 1, context.Target, context.Skill.Id, skill: context.Skill));

    bool CorrectMiss(BattleDamageContext context, IRandomService random) =>
        Probability.RollChance(random, context.Source.Adjust(BattleRuleValue.Accuracy,
            context.Source.GetStat(StatType.Accuracy), 1, context.Target, context.Skill.Id, skill: context.Skill));

    BattleDamageCalculationContext Prepare(BattleDamageContext context);
    BattleDamageResult Resolve(BattleDamageCalculationContext context, IRandomService? random);
}

public sealed class StandardBattleFormula : IBattleFormula
{
    public static StandardBattleFormula Default { get; } = new();

    public BattleDamageCalculationContext Prepare(BattleDamageContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var damageContext = new BattleDamageCalculationContext(context.Source, context.Target, context.Skill);
        if (context.Skill.Power <= 0)
        {
            return damageContext;
        }

        var source = context.Source;
        var target = context.Target;
        var sourceCharacter = source.Character;
        var sourceInternalSkill = GetEquippedInternalSkill(sourceCharacter);
        var targetInternalSkill = GetEquippedInternalSkill(target.Character);

        var skillTypeStat = ResolveSkillTypeStat(context.Skill.WeaponType);
        var skillTypeValue = source.GetStat(skillTypeStat);
        var internalAffinity = ResolveInternalAffinity(context.Skill, sourceInternalSkill);
        var attackBase = context.Skill.Power
            * (2d + skillTypeValue / 200d)
            * 2.5d
            * (4d + source.GetStat(StatType.Bili) / 120d)
            * (1d + internalAffinity);

        var weaponBonusMultiplier = 1d + source.GetWeaponBonusValue(context.Skill.WeaponType, 0d);
        var attackLow = attackBase * weaponBonusMultiplier + source.GetStat(StatType.Attack) / 2d;
        var attackHigh = attackBase
            * (1d + (sourceInternalSkill?.AttackRatio ?? 0d))
            * weaponBonusMultiplier
            + source.GetStat(StatType.Attack);
        if (attackHigh < attackLow)
        {
            (attackLow, attackHigh) = (attackHigh, attackLow);
        }

        var criticalChance = source.GetStat(StatType.Fuyuan) / 1000d
            * (1d + (sourceInternalSkill?.CriticalRatio ?? 0d))
            * (1d + internalAffinity)
            + source.GetStat(StatType.CritChance)
            - target.GetStat(StatType.AntiCritChance);
        var defence = 150d
            + (10d + target.GetStat(StatType.Dingli) / 40d + target.GetStat(StatType.Gengu) / 70d)
            * 8d
            * (1d + (targetInternalSkill?.DefenceRatio ?? 0d))
            + target.GetStat(StatType.Defence);

        var ruleSettings = context.RuleSettings ?? BattleRuleSettings.Neutral;
        ApplyBattleRuleSettings(ruleSettings, source, target, ref attackLow, ref attackHigh, ref defence);

        damageContext.AttackLow = attackLow;
        damageContext.AttackHigh = attackHigh;
        damageContext.CriticalChance = criticalChance;
        damageContext.CriticalMultiplier = 1.5d + source.GetStat(StatType.CritMult);
        damageContext.Defence = defence;
        return damageContext;
    }

    public BattleDamageResult Resolve(BattleDamageCalculationContext context, IRandomService? random)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (context.Skill.Power <= 0)
        {
            return new BattleDamageResult(0, IsCritical: false, CriticalChance: 0d, DefenceReduction: 0d);
        }

        var attackLow = context.Evaluate(
            BattleDamageContextField.SourceAttackLow,
            context.Evaluate(BattleDamageContextField.SourceAttack, context.AttackLow));
        var attackHigh = context.Evaluate(
            BattleDamageContextField.SourceAttackHigh,
            context.Evaluate(BattleDamageContextField.SourceAttack, context.AttackHigh));
        if (attackHigh < attackLow)
        {
            (attackLow, attackHigh) = (attackHigh, attackLow);
        }

        var criticalChance = Math.Clamp(
            context.Evaluate(BattleDamageContextField.CriticalChance, context.CriticalChance),
            0d,
            1d);
        criticalChance = context.Source.Adjust(BattleRuleValue.CriticalChance, criticalChance, 1, context.Target, context.Skill.Id, skill: context.Skill);
        var criticalMultiplier = Math.Max(
            1d,
            context.Evaluate(BattleDamageContextField.CriticalMultiplier, context.CriticalMultiplier));
        var defence = Math.Max(0d, context.Evaluate(BattleDamageContextField.TargetDefence, context.Defence));
        var isCritical = random != null && Probability.RollChance(random, criticalChance);
        var attack = random == null ? (attackLow + attackHigh) / 2d : Roll(random, attackLow, attackHigh);
        var reduction = Math.Clamp(BattleDamageCalculator.CalculateDefenceReduction(defence), 0d, 0.9d);
        var factor = random == null ? 1 + criticalChance * (criticalMultiplier - 1) : isCritical ? criticalMultiplier : 1d;
        var share = random == null ? criticalChance * criticalMultiplier / factor : isCritical ? 1d : 0d;
        var amount = (int)context.Evaluate(BattleDamageContextField.FinalDamage, attack * factor * (1d - reduction));
        return new BattleDamageResult(
            (int)context.Source.Adjust(BattleRuleValue.SkillDamage, Math.Max(0, amount), 10_000_000,
                context.Target, context.Skill.Id, skill: context.Skill, criticalDamageShare: share),
            isCritical, criticalChance, reduction);
    }

    private static double Roll(IRandomService random, double lowInclusive, double highInclusive)
    {
        if (Math.Abs(highInclusive - lowInclusive) < double.Epsilon)
        {
            return lowInclusive;
        }

        return lowInclusive + (highInclusive - lowInclusive) * random.NextDouble();
    }

    private static InternalSkillInstance? GetEquippedInternalSkill(CharacterInstance character) =>
        character.GetInternalSkills()
            .FirstOrDefault(static skill => skill.IsEquipped);

    private static double ResolveInternalAffinity(SkillInstance skill, InternalSkillInstance? internalSkill)
    {
        if (internalSkill is null)
        {
            return 0d;
        }

        if (skill.IsHarmony)
        {
            return Math.Max(internalSkill.Yin, internalSkill.Yang) / 100d;
        }

        return skill.Affinity switch
        {
            > 0d => skill.Affinity * internalSkill.Yang / 100d,
            < 0d => -skill.Affinity * internalSkill.Yin / 100d,
            _ => 0d,
        };
    }

    private static StatType ResolveSkillTypeStat(WeaponType weaponType) =>
        weaponType switch
        {
            WeaponType.Quanzhang => StatType.Quanzhang,
            WeaponType.Jianfa => StatType.Jianfa,
            WeaponType.Daofa => StatType.Daofa,
            WeaponType.Qimen => StatType.Qimen,
            WeaponType.InternalSkill => StatType.Gengu,
            _ => throw new InvalidOperationException($"Unsupported skill weapon type '{weaponType}'."),
        };

    private static void ApplyBattleRuleSettings(
        BattleRuleSettings settings,
        BattleUnit source,
        BattleUnit target,
        ref double attackLow,
        ref double attackHigh,
        ref double defence)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(settings.Round, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(settings.RoundEnemyAttackAddRatio);
        ArgumentOutOfRangeException.ThrowIfNegative(settings.RoundEnemyDefenceAddRatio);

        if (settings.EnableRoundEnemyAttackDefenceScaling && settings.Round > 1)
        {
            if (source.Team != settings.PlayerTeam)
            {
                var attackMultiplier = 1d + settings.RoundEnemyAttackAddRatio * (settings.Round - 1);
                attackLow *= attackMultiplier;
                attackHigh *= attackMultiplier;
            }

            if (target.Team != settings.PlayerTeam)
            {
                defence *= 1d + settings.RoundEnemyDefenceAddRatio * (settings.Round - 1);
            }
        }

        if (settings.EnableDifficultyDamageScaling && settings.Difficulty == GameDifficulty.Normal)
        {
            var difficultyMultiplier = source.Team == settings.PlayerTeam ? 2d : 0.5d;
            attackLow *= difficultyMultiplier;
            attackHigh *= difficultyMultiplier;
        }
    }

}

public sealed record BattleDamageContext(
    BattleUnit Source,
    BattleUnit Target,
    SkillInstance Skill,
    BattleRuleSettings? RuleSettings = null);

public sealed record BattleDamageResult(
    int Amount,
    bool IsCritical,
    double CriticalChance,
    double DefenceReduction);
