using System.Text.Json;
using Game.Application;
using Game.Application.Mods;
using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Model.Character;
using Game.Core.Model.Skills;
using Game.Core.Model;
using Game.Core.Serialization;

namespace Game.Tests;

public sealed class ModuleArchitectureTests
{
    [Fact]
    public void ReplacementCannotEraseAnotherOwnerOrDecorator()
    {
        var services = ModRuntimeRegistry.CreateDefault();
        services.Replace<ResourceGrowthRule>((_, _) => 20, "one");
        var error = Assert.Throws<InvalidOperationException>(() =>
            services.Replace<ResourceGrowthRule>((_, _) => 30, "two"));
        Assert.Contains("one", error.Message);
        Assert.Contains("two", error.Message);
        Assert.Throws<InvalidOperationException>(() => services.Register<ResourceGrowthRule>((_, _) => 10, "three"));
        services.Decorate<ResourceGrowthRule>(previous => (c, n) => previous(c,n) + 1, "bonus");
        services.Decorate<ResourceGrowthRule>(previous => (c, n) => previous(c,n) * 2, "boost");
        Assert.Equal(42, services.GetRequired<ResourceGrowthRule>()(new(), 1));
        services.Decorate<RoundStartRule>(previous => previous, "round");
        Assert.Throws<InvalidOperationException>(() => services.Replace<RoundStartRule>(ProgressionRules.StartRound, "late"));
    }

    [Fact]
    public void RoundPlanAndGrowthUseLiveSessionRound()
    {
        var services = ModRuntimeRegistry.CreateDefault();
        services.Replace<ResourceGrowthRule>((_, n) => n * 5000, "growth");
        services.Decorate<RoundStartRule>(previous => (round, restart) =>
            previous(round, restart) with { Silver = 777, CarryChest = false }, "new-round");
        var hero = TestContentFactory.CreateCharacterDefinition("hero");
        var session = new GameSession(new(), TestContentFactory.CreateRepository(characters:[hero]),
            config:new GameConfig {InitialPartyCharacterIds = ["hero"]}, runtimeServices: services);
        Assert.Equal(5000, session.CharacterResourceLimitPolicy.GetMaxHpMp());
        session.SessionFlowService.StartNextRound();
        Assert.Equal(10000, session.CharacterResourceLimitPolicy.GetMaxHpMp());
        Assert.Equal(777, session.State.Currency.Silver);
    }

    [Fact]
    public void SlotIdsRoundTripAsValuesAndSaveKeys()
    {
        var slot = new EquipmentSlotType("example.mount");
        var config = new GameConfig { EquipmentSlots = [new(slot, "坐骑")] };
        var json = JsonSerializer.Serialize(config.EquipmentSlots, GameJson.Default);
        Assert.Equal(slot, JsonSerializer.Deserialize<EquipmentSlotDefinition[]>(json, GameJson.Default)![0].Id);
        var keys = new Dictionary<EquipmentSlotType,string> { [slot] = "horse", [EquipmentSlotType.Book] = "book" };
        var save = JsonSerializer.Serialize(keys,GameJson.Default);
        Assert.Contains("\"book\"",save);
        Assert.Equal(keys,JsonSerializer.Deserialize<Dictionary<EquipmentSlotType,string>>(save,GameJson.Default));
        Assert.Throws<ArgumentException>(() => new GameConfig { EquipmentSlots = [new(slot,"a"),new(slot,"b")] });
    }

    [Fact]
    public void CraftAggregatesRepeatedCostsAndCommitsBothContainersOnce()
    {
        var a = new NormalItemDefinition { Id="a", Name="a", Type=ItemType.Utility, ConsumeOnUse=false };
        var b = a with { Id="b", Name="b" };
        var services = ModRuntimeRegistry.CreateDefault();
        services.Decorate<CraftRecipeRule>(prior => input => prior(input) with { Quantity = 2 }, "bonus");
        var session = new GameSession(new(), TestContentFactory.CreateRepository(items:[a,b]), runtimeServices: services);
        var bag = session.InventoryService;
        bag.AddItem(a, 2);
        var recipe = new CraftRecipe("b", [new("a", 1), new("a", 1), new("b", 1, ItemContainer.Chest)]);
        Assert.True(session.ItemTransactions.Craft(recipe).MissingMaterials);
        Assert.Equal(2, bag.GetItemCount(a));
        session.ChestService.AddItem("b");
        var updates = 0;
        session.Events.Subscribe<InventoryChangedEvent>(_ =>
        {
            Assert.Equal(0, session.ChestService.GetItemCount(b));
            Assert.Equal(2, bag.GetItemCount(b));
            updates++;
        });
        session.Events.Subscribe<ChestChangedEvent>(_ => updates++);
        Assert.False(session.ItemTransactions.Craft(recipe with { Materials = [new("a", 1), new("a", 2)] }).Success);
        Assert.Equal(0, updates);
        Assert.True(session.ItemTransactions.Craft(recipe).Success);
        Assert.Equal(0, bag.GetItemCount(a));
        Assert.Equal(2, updates);
    }

    [Fact]
    public void GrowthRulesFollowCharactersThroughBattleAndRestoreWithoutChangingSharedConfig()
    {
        var services = ModRuntimeRegistry.CreateDefault();
        services.Replace(CharacterGrowthRules.Default with
        {
            Threshold = _ => 10, CastExperience = _ => 11,
            Reward = (_, level, baseline) => baseline with { Points = level }
        }, "characters");
        services.Decorate<SkillGrowthRules>(prior => prior with
        {
            Threshold = (skill, level) => skill.SkillKind == SkillKind.Internal ? 8 : 5 * level,
            CastExperience = _ => 10, MaxLevel = (_, _, _, _) => 3
        }, "skills");
        var config = new GameConfig();
        var definition = TestContentFactory.CreateCharacterDefinition("hero", level: 2);
        var template = TestContentFactory.CreateGrowTemplate("default");
        var attack = TestContentFactory.CreateExternalSkill("attack");
        var inner = TestContentFactory.CreateInternalSkill("inner");
        var repo = TestContentFactory.CreateRepository(characters:[definition], growTemplates:[template],
            externalSkills:[attack], internalSkills:[inner]);
        var initial = new NewGameStateFactory(repo, services.ResolveConfig(config)).Create(["hero"]);
        var session = new GameSession(initial, repo, config: config, runtimeServices: services);
        var hero = session.State.Party.GetMember("hero");
        Assert.Equal(10, hero.Experience);
        Assert.Same(GrowthRules.Default, config.Growth);
        session.CharacterService.LevelUp("hero");
        Assert.Equal(3, hero.Level);
        Assert.Equal(3, hero.UnspentStatPoints);
        hero.SetExternalSkillState(attack, 1, 0, true);
        hero.SetInternalSkillState(inner, 1, 0);
        hero.EquipInternalSkill("inner");
        var unit = new BattleUnit("hero", hero, 1, new(0, 0));
        var state = new BattleState(new BattleGrid(4, 4), [unit]);
        using var command = state.BeginCommand();
        var resolver = new BattleGrowthResolver(session.SkillMaxLevelPolicy.GetMaxLevel, _ => template, _ => 20, _ => true);
        resolver.ApplySkillUseGrowth(state, unit, hero.ExternalSkills.Single());
        Assert.Equal((4, 31, 7), (hero.Level, hero.Experience, hero.UnspentStatPoints));
        var restored = CharacterMapper.FromRecord(CharacterMapper.ToRecord(hero), repo, session.Config);
        Assert.Equal((1, 10), CharacterLevelProgression.GetDisplayProgress(restored.Level, restored.Experience, 20, restored.Growth.Character));
        var external = restored.ExternalSkills.Single();
        Assert.Equal((2, 5, 10), (external.Level, external.Exp, external.LevelUpExp));
        var equipped = restored.InternalSkills.Single();
        Assert.Equal((2, 2, 8), (equipped.Level, equipped.Exp, equipped.LevelUpExp));
        Assert.Equal(3, session.SkillMaxLevelPolicy.GetMaxLevel(external));
        resolver.ApplySkillUseGrowth(state, unit, hero.InternalSkills.Single());
        Assert.Equal((3, 4), (hero.InternalSkills.Single().Level, hero.InternalSkills.Single().Exp));
    }

    [Fact]
    public void InvalidGrowthRulesLeaveOriginalProgressUntouched()
    {
        var rules = new GrowthRules(CharacterGrowthRules.Default with { Threshold = _ => 0 },
            SkillGrowthRules.Default with { Threshold = (_, level) => level == 1 ? 1 : 0 });
        var hero = CharacterMapper.CreateInitial("hero", TestContentFactory.CreateCharacterDefinition("hero"),
            new(), new GameConfig().WithGrowth(rules));
        var skill = new ExternalSkillInstance(TestContentFactory.CreateExternalSkill("test"), hero, true);
        Assert.Throws<ArgumentOutOfRangeException>(() => SkillExperienceProgression.TryAddExperience(skill, 5, 10));
        Assert.Equal((1, 0), (skill.Level, skill.Exp));
        Assert.Throws<ArgumentOutOfRangeException>(() => CharacterExperienceProgression.TryAddExperience(
            hero, 5, 10, TestContentFactory.CreateGrowTemplate("default")));
        Assert.Equal((1, 0), (hero.Level, hero.Experience));
    }

    [Fact]
    public void ExchangesRejectOverflowAndOnlyPublishCommittedState()
    {
        var a = new NormalItemDefinition {Id="a",Name="a",Type=ItemType.Utility,ConsumeOnUse=false};
        var b = a with {Id="b",Name="b"};
        var session = new GameSession(new(),TestContentFactory.CreateRepository(items:[a,b]));
        var entry = session.InventoryService.AddItem(a);
        session.InventoryService.AddItem(b,int.MaxValue);
        var calls = 0;
        session.Events.Subscribe<InventoryChangedEvent>(_ =>
        {
            calls++;
            Assert.Equal(0,session.InventoryService.GetItemCount(a));
            Assert.Equal(1,session.ChestService.GetItemCount(b));
        });
        Assert.False(session.ItemTransactions.Exchange(ItemContainer.Bag,entry,1,ItemContainer.Bag,"b").Success);
        Assert.Equal(1,session.InventoryService.GetItemCount(a));
        Assert.Equal(0,calls);
        Assert.True(session.ItemTransactions.Exchange(ItemContainer.Bag,entry,1,ItemContainer.Chest,"b").Success);
        Assert.False(session.ItemTransactions.Exchange(ItemContainer.Bag,entry,1,ItemContainer.Chest,"b").Success);
        Assert.Equal(1,calls);
    }
}
