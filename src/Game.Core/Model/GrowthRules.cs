using Game.Core.Model.Character;
using Game.Core.Model.Skills;

namespace Game.Core.Model;

public sealed record LevelReward(IReadOnlyDictionary<StatType, int> Stats, int Points);

public sealed record CharacterGrowthRules
{
    public static CharacterGrowthRules Default { get; } = new();
    public Func<int, int> Threshold { get; init; } = CharacterLevelProgression.GetLevelUpExperience;
    public Func<CharacterInstance, int, int> Gain { get; init; } = ExperienceGainPolicy.Resolve;
    public Func<CharacterInstance, int> CastExperience { get; init; } = static _ => 3;
    public Func<string, int, LevelReward, LevelReward> Reward { get; init; } = static (_, _, reward) => reward;

    public int Required(int level)
    {
        var value = Threshold(level);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
        return value;
    }
}

public sealed record SkillGrowthRules
{
    public static SkillGrowthRules Default { get; } = new();
    public Func<CharacterInstance, int> CastExperience { get; init; } = SkillExperienceProgression.CalculateBattleUseExperience;
    public Func<CharacterInstance, int, int> Gain { get; init; } = ExperienceGainPolicy.Resolve;
    public Func<SkillInstance, int, int> Threshold { get; init; } = static (skill, level) => skill switch
    {
        ExternalSkillInstance external => (int)((level / 4f) * ((float)external.Definition.Hard + 1f) / 4f * 15f * 8f),
        InternalSkillInstance inner => (int)(((level + 4d) / 4d) * ((inner.Definition.Hard + 4d) / 4d) * 40d),
        _ => throw new NotSupportedException(skill.Id)
    };
    public Func<string, int, int, int, int> MaxLevel { get; init; } =
        static (_, baseLevel, profileBonus, roundBonus) => checked(baseLevel + profileBonus + roundBonus);

    public int Required(SkillInstance skill, int level)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(level);
        var value = Threshold(skill, level);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
        return value;
    }
}

public sealed record GrowthRules(CharacterGrowthRules Character, SkillGrowthRules Skill)
{
    public static GrowthRules Default { get; } = new(CharacterGrowthRules.Default, SkillGrowthRules.Default);
}
