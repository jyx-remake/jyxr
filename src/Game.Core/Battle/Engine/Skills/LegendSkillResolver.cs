using Game.Core.Abstractions;
using Game.Core.Affix;
using Game.Core.Definitions.Skills;
using Game.Core.Model;
using Game.Core.Model.Character;
using Game.Core.Model.Skills;
using Game.Core;

namespace Game.Core.Battle;

public sealed class LegendSkillResolver
{
    public SkillInstance Resolve(
        IReadOnlyList<LegendSkillDefinition> definitions,
        SkillInstance baseSkill,
        IRandomService random,
        BattleUnit? caster = null)
    {
        ArgumentNullException.ThrowIfNull(definitions);
        ArgumentNullException.ThrowIfNull(baseSkill);
        ArgumentNullException.ThrowIfNull(random);

        foreach (var definition in definitions)
        {
            if (!CanTrigger(definition, baseSkill, caster))
            {
                continue;
            }

            var triggerChance = ResolveTriggerChance(definition, baseSkill.Owner);
            if (caster != null)
                triggerChance = caster.Adjust(BattleRuleValue.LegendChance, triggerChance, 1d,
                    contentId: definition.Id, skill: baseSkill);
            if (!Probability.RollChance(random, triggerChance))
            {
                continue;
            }

            return new LegendSkillInstance(definition, baseSkill);
        }

        return baseSkill;
    }

    private static bool CanTrigger(LegendSkillDefinition definition, SkillInstance baseSkill, BattleUnit? caster)
    {
        if (!string.Equals(definition.StartSkill, baseSkill.Id, StringComparison.Ordinal))
        {
            return false;
        }

        if (baseSkill.Level < definition.RequiredLevel)
        {
            return false;
        }

        return definition.Conditions.All(condition => IsConditionSatisfied(baseSkill.Owner, caster, condition));
    }

    private static double ResolveTriggerChance(LegendSkillDefinition definition, CharacterInstance owner)
    {
        var wuxingMultiplier = 1d + owner.GetStat(StatType.Wuxing) / 150d * 0.2d;
        var chanceMultiplier = owner.GetLegendChanceValue(definition.Id, wuxingMultiplier);
        if (owner.Traits.Contains(TraitId.BroadLearning))
        {
            chanceMultiplier += 0.5d;
        }

        var chance = definition.Probability * chanceMultiplier;
        return Math.Clamp(chance, 0d, 1d);
    }

    private static bool IsConditionSatisfied(
        CharacterInstance owner,
        BattleUnit? caster,
        LegendSkillConditionDefinition condition) =>
        condition switch
        {
            RequiredExternalSkillLevelLegendConditionDefinition externalSkill =>
                owner.GetExternalSkills().Any(skill =>
                    string.Equals(skill.Id, externalSkill.TargetId, StringComparison.Ordinal) &&
                    skill.Level >= externalSkill.Level),
            RequiredInternalSkillLevelLegendConditionDefinition internalSkill =>
                owner.GetInternalSkills().Any(skill =>
                    string.Equals(skill.Id, internalSkill.TargetId, StringComparison.Ordinal) &&
                    skill.Level >= internalSkill.Level),
            RequiredSpecialSkillLegendConditionDefinition specialSkill =>
                owner.GetSpecialSkills().Any(skill =>
                    string.Equals(skill.Id, specialSkill.TargetId, StringComparison.Ordinal)),
            RequiredTalentLegendConditionDefinition talent =>
                owner.HasEffectiveTalent(talent.TargetId),
            RequiredBuffLegendConditionDefinition buff =>
                caster?.TryGetBuff(buff.TargetId) is { } activeBuff &&
                activeBuff.Level >= buff.Level,
            _ => throw new NotSupportedException($"Unsupported legend skill condition '{condition.GetType().Name}'.")
        };
}
