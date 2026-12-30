using Game.Core.Definitions;

namespace Game.Core.Model.Character;

public sealed record CharacterExperienceChange(
    CharacterInstance Character,
    int AddedExperience,
    int OldLevel,
    int NewLevel)
{
    public bool LeveledUp => NewLevel > OldLevel;
}

public static class CharacterExperienceProgression
{
    public const string DefaultGrowTemplateId = "default";
    public const int DefaultLevelUpGrantedStatPoints = 2;

    public static CharacterExperienceChange TryAddExperience(
        CharacterInstance character,
        int experience,
        int maxLevel,
        Func<GrowTemplateDefinition> growTemplateResolver,
        int levelUpGrantedStatPoints = DefaultLevelUpGrantedStatPoints)
    {
        ArgumentNullException.ThrowIfNull(character);
        ArgumentNullException.ThrowIfNull(growTemplateResolver);
        ArgumentOutOfRangeException.ThrowIfNegative(experience);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxLevel, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(levelUpGrantedStatPoints);

        var rules = character.Growth.Character;
        var addedExperience = rules.Gain(character, experience);
        ArgumentOutOfRangeException.ThrowIfNegative(addedExperience);
        var oldLevel = character.Level;

        var resolvedLevel = Math.Max(
            oldLevel,
            CharacterLevelProgression.ResolveLevel(checked(character.Experience + addedExperience), maxLevel, rules));
        if (resolvedLevel > oldLevel)
        {
            ApplyLevelUps(character, oldLevel, resolvedLevel, growTemplateResolver(), levelUpGrantedStatPoints);
            character.RebuildSnapshot();
        }

        character.GrantExperience(addedExperience);
        return new CharacterExperienceChange(character, addedExperience, oldLevel, character.Level);
    }

    public static CharacterExperienceChange TryAddExperience(
        CharacterInstance character,
        int experience,
        int maxLevel,
        GrowTemplateDefinition growTemplate,
        int levelUpGrantedStatPoints = DefaultLevelUpGrantedStatPoints)
    {
        ArgumentNullException.ThrowIfNull(growTemplate);
        return TryAddExperience(
            character,
            experience,
            maxLevel,
            () => growTemplate,
            levelUpGrantedStatPoints);
    }

    private static void ApplyLevelUps(
        CharacterInstance character,
        int oldLevel,
        int newLevel,
        GrowTemplateDefinition growTemplate,
        int levelUpGrantedStatPoints)
    {
        var baseline = new LevelReward(growTemplate.StatGrowth, levelUpGrantedStatPoints);
        var points = character.UnspentStatPoints;
        var stats = new Dictionary<StatType, int>();
        for (var level = oldLevel + 1; level <= newLevel; level++)
        {
            var reward = character.Growth.Character.Reward(character.Id, level, baseline);
            ArgumentOutOfRangeException.ThrowIfNegative(reward.Points);
            points = checked(points + reward.Points);
            foreach (var (stat, delta) in reward.Stats)
            {
                if (delta == 0 || stat == StatType.Wuxue) continue;
                var value = checked(stats.GetValueOrDefault(stat, character.BaseStats.GetValueOrDefault(stat)) + delta);
                if (value < 0) throw new InvalidOperationException($"Base stat '{stat}' cannot be less than zero.");
                stats[stat] = value;
            }
        }

        character.SetLevel(newLevel);
        character.SetUnspentStatPoints(points);
        foreach (var (stat, value) in stats)
            character.AddBaseStat(stat, value - character.BaseStats.GetValueOrDefault(stat));
    }
}
