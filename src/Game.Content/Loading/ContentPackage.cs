using Game.Core.Definitions;
using Game.Core.Definitions.Skills;

namespace Game.Content.Loading;

public sealed class ContentPackage
{
    public List<BattleDefinition> Battles { get; init; } = [];
    public List<ScopedBattleEffectDefinition> ScopedBattleEffects { get; init; } = [];
    public List<CharacterDefinition> Characters { get; init; } = [];
    public List<ExternalSkillDefinition> ExternalSkills { get; init; } = [];
    public List<GameTipDefinition> GameTips { get; init; } = [];
    public List<GrowTemplateDefinition> GrowTemplates { get; init; } = [];
    public List<InternalSkillDefinition> InternalSkills { get; init; } = [];
    public List<LegendSkillDefinition> LegendSkills { get; init; } = [];
    public List<MapDefinition> Maps { get; init; } = [];
    public List<WorldTriggerDefinition> WorldTriggers { get; init; } = [];
    public List<QuestDefinition> Quests { get; init; } = [];
    public List<FieldDefinition> Fields { get; init; } = [];
    public List<RuleDefinition> Rules { get; init; } = [];
    public List<ModActionDefinition> Actions { get; init; } = [];
    public List<SubscriptionDefinition> Subscriptions { get; init; } = [];
    public List<ModViewDefinition> Views { get; init; } = [];
    public List<ModCollectionDefinition> Collections { get; init; } = [];
    public List<ResourceDefinition> Resources { get; init; } = [];
    public List<SectDefinition> Sects { get; init; } = [];
    public List<ShopDefinition> Shops { get; init; } = [];
    public List<SpecialSkillDefinition> SpecialSkills { get; init; } = [];
    public List<ItemDefinition> Items { get; init; } = [];
    public List<ItemTagDefinition> ItemTags { get; init; } = [];
    public List<EquipmentRandomAffixTableDefinition> RandomAffixTables { get; init; } = [];
    public List<BuffDefinition> Buffs { get; init; } = [];
    public List<TalentDefinition> Talents { get; init; } = [];
    public List<TowerDefinition> Towers { get; init; } = [];
}
