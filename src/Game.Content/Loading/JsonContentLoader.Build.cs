using Game.Core.Definitions;
using Game.Core.Definitions.Skills;
using Game.Core.Affix;
using Game.Core.Model;
using Game.Core.Story;

namespace Game.Content.Loading;

public sealed partial class JsonContentLoader
{
    private static InMemoryContentRepository BuildRepository(
        ContentPackage package,
        IReadOnlyDictionary<string, StoryScript> storyScripts)
    {
        var repository = new InMemoryContentRepository
        {
            Battles = IndexById(package.Battles, "Battle"),
            BattleAiProfiles = BuildAiProfiles(package),
            ScopedBattleEffects = IndexById(package.ScopedBattleEffects, "ScopedBattleEffect"),
            Characters = IndexById(package.Characters, "Character"),
            ExternalSkills = IndexById(package.ExternalSkills, "ExternalSkill"),
            GameTips = IndexById(package.GameTips, "GameTip"),
            GrowTemplates = IndexById(package.GrowTemplates, "GrowTemplate"),
            InternalSkills = IndexById(package.InternalSkills, "InternalSkill"),
            LegendSkills = package.LegendSkills.ToList(),
            Maps = IndexById(package.Maps, "Map"),
            WorldTriggers = package.WorldTriggers.ToList(),
            Resources = IndexById(package.Resources, "Resource"),
            Sects = IndexOrderedById(package.Sects, "Sect"),
            Shops = IndexById(package.Shops, "Shop"),
            SpecialSkills = IndexById(package.SpecialSkills, "SpecialSkill"),
            StoryScripts = new Dictionary<string, StoryScript>(storyScripts, StringComparer.Ordinal),
            StorySegments = BuildStorySegments(storyScripts),
            Items = BuildItems(package),
            ItemTags = IndexById(package.ItemTags, "ItemTag"),
            EquipmentRandomAffixTables = package.RandomAffixTables.ToList(),
            Buffs = IndexById(package.Buffs, "Buff"),
            Talents = IndexById(package.Talents, "Talent"),
            Equipments = IndexById(package.Items.OfType<EquipmentDefinition>(), "Equipment"),
            Towers = IndexById(package.Towers, "Tower"),
        };

        ValidateItemTags(repository);
        ResolveItemTags(repository);

        ResolveAffixes(repository);

        foreach (var effect in repository.ScopedBattleEffects.Values)
        {
            foreach (var affix in effect.Affixes)
            {
                affix.Resolve(repository);
            }
        }

        foreach (var definition in repository.SpecialSkills.Values)
        {
            definition.Resolve(repository);
        }

        foreach (var definition in repository.ExternalSkills.Values)
        {
            definition.Resolve(repository);
        }

        foreach (var definition in repository.InternalSkills.Values)
        {
            definition.Resolve(repository);
        }

        foreach (var definition in repository.Characters.Values)
        {
            definition.Resolve(repository);
        }

        foreach (var definition in repository.LegendSkills)
        {
            definition.Resolve(repository);
        }

        return repository;
    }

    private static void ResolveItemTags(InMemoryContentRepository repository)
    {
        foreach (var item in repository.Items.Values)
        {
            item.ResolveTags(repository);
        }
    }

    private static void ResolveAffixes(InMemoryContentRepository repository)
    {
        var providers = repository.Talents.Values
            .Cast<IAffixProvider>()
            .Concat(repository.Buffs.Values)
            .Concat(repository.Equipments.Values);

        foreach (var provider in providers)
        {
            foreach (var affix in provider.Affixes)
            {
                affix.Resolve(repository);
            }
        }

        foreach (var skill in repository.ExternalSkills.Values)
        {
            foreach (var affix in skill.Affixes)
            {
                var effect = affix.Effect;
                Ensure(effect is not null, $"ExternalSkill '{skill.Id}' has skill affix without effect.");
                effect!.Resolve(repository);
            }
        }

        foreach (var skill in repository.InternalSkills.Values)
        {
            foreach (var affix in skill.Affixes)
            {
                var effect = affix.Effect;
                Ensure(effect is not null, $"InternalSkill '{skill.Id}' has skill affix without effect.");
                effect!.Resolve(repository);
            }
        }
    }

    private static Dictionary<string, ItemDefinition> BuildItems(ContentPackage package) =>
        package.Items.ToDictionary(
            definition => definition.Id,
            StringComparer.Ordinal);

    private static Dictionary<string, StorySegmentEntry> BuildStorySegments(
        IReadOnlyDictionary<string, StoryScript> storyScripts)
    {
        var segments = new Dictionary<string, StorySegmentEntry>(StringComparer.Ordinal);
        var allSegments = storyScripts
            .SelectMany(static entry => entry.Value.Segments)
            .ToList();
        var combinedScript = new StoryScript(allSegments);

        foreach (var (scriptId, script) in storyScripts)
        {
            foreach (var segment in script.Segments)
            {
                Ensure(segments.TryAdd(segment.Name, new StorySegmentEntry(segment.Name, scriptId, combinedScript, segment)),
                    $"Story segment '{segment.Name}' is duplicated.");
            }
        }

        return segments;
    }

    private static IReadOnlyDictionary<string, BattleAiProfile> BuildAiProfiles(ContentPackage package)
    {
        var templates = BattleAiProfile.Templates.ToDictionary(p => p.Id, StringComparer.Ordinal);
        var profiles = new Dictionary<string, BattleAiProfile>(templates, StringComparer.Ordinal);
        var skills = package.ExternalSkills.Select(s => s.Id)
            .Concat(package.InternalSkills.Select(s => s.Id))
            .Concat(package.SpecialSkills.Select(s => s.Id))
            .Concat(package.ExternalSkills.SelectMany(s => s.FormSkills).Select(s => s.Id))
            .Concat(package.InternalSkills.SelectMany(s => s.FormSkills).Select(s => s.Id))
            .ToHashSet(StringComparer.Ordinal);
        foreach (var d in package.BattleAiProfiles)
        {
            Ensure(!string.IsNullOrWhiteSpace(d.Id), "BattleAiProfile requires an id.");
            var name = $"BattleAiProfile '{d.Id}'";
            Ensure(d.Base is not null && templates.ContainsKey(d.Base), $"{name}: unknown template '{d.Base}'.");
            var profile = templates[d.Base!].Apply(d);
            Ensure(profiles.TryAdd(d.Id, profile), $"{name}: duplicate or reserved id.");
            int[] percentages = [profile.Attack, profile.Kill, profile.Survival, profile.AreaAttack,
                profile.Control, profile.Support, profile.Protection, profile.ResourceSaving, profile.RestHpPercent];
            Ensure(percentages.All(v => v is >= 0 and <= 100), $"{name}: weights and restHpPercent must be 0..100.");
            Ensure(profile.PreferredDistance is >= 0 and <= 13, $"{name}: preferredDistance must be 0..13.");
            if (profile.SkillPreferences is { } preferences)
                foreach (var (id, value) in preferences)
                {
                    Ensure(skills.Contains(id), $"{name}: unknown skill '{id}'.");
                    Ensure(value is > 0 and <= 10, $"{name}: skillPreferences.{id} must be in (0,10].");
                }
            if (profile.WeaponPreferences is { } weapons)
                foreach (var (weapon, value) in weapons)
                    Ensure(Enum.IsDefined(weapon) && value is > 0 and <= 10,
                        $"{name}: invalid weaponPreferences.{weapon} (expected multiplier in (0,10]).");
        }
        return profiles;
    }

    private static Dictionary<string, TDefinition> IndexById<TDefinition>(IEnumerable<TDefinition> definitions, string typeName)
        where TDefinition : class
    {
        var indexed = new Dictionary<string, TDefinition>(StringComparer.Ordinal);
        foreach (var definition in definitions)
        {
            var id = (string?)typeof(TDefinition).GetProperty("Id")?.GetValue(definition);
            Ensure(!string.IsNullOrWhiteSpace(id), $"{typeName} definition has empty id.");
            Ensure(indexed.TryAdd(id!, definition), $"{typeName} '{id}' is duplicated.");
        }

        return indexed;
    }

    private static OrderedDictionary<string, TDefinition> IndexOrderedById<TDefinition>(
        IEnumerable<TDefinition> definitions,
        string typeName)
        where TDefinition : class =>
        new(
            definitions.Select(definition => KeyValuePair.Create(GetDefinitionId(definition, typeName), definition)),
            StringComparer.Ordinal);

    private static string GetDefinitionId<TDefinition>(TDefinition definition, string typeName)
        where TDefinition : class
    {
        var id = (string?)typeof(TDefinition).GetProperty("Id")?.GetValue(definition);
        Ensure(!string.IsNullOrWhiteSpace(id), $"{typeName} definition has empty id.");
        return id!;
    }
}
