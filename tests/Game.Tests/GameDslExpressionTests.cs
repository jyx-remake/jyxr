using Game.Application;
using Game.Core.Abstractions;
using Game.Core.Model;

namespace Game.Tests;

public sealed class GameDslExpressionTests
{
    [Fact]
    public void SaveSlotTitleFollowsTheLoadedState()
    {
        var session = new GameSession(new GameState(), TestContentFactory.CreateRepository());
        var expression = new ExpressionParser().ParseExpression("save_slot_title()");
        string Title() => new ExpressionEvaluator().Evaluate(expression,
            new GameExpressionEnvironment(session).Create()).AsString("test");
        Assert.Empty(Title());
        session.SaveGameService.RecordSlot("存档1");
        Assert.Equal("存档1", Title());
        session.SaveGameService.LoadSave(session.SaveGameService.CreateSave(), "快速存档");
        Assert.Equal("快速存档", Title());
        session.ReplaceState(new GameState());
        Assert.Empty(Title());
    }

    [Fact]
    public void AdventureViewQueriesReadLiveSessionLimitsAndProgress()
    {
        var session = new GameSession(new GameState(), TestContentFactory.CreateRepository());
        var environment = new GameExpressionEnvironment(session).Create();
        session.State.SpecialBattle.MarkTrialCompleted("hero");
        session.Profile.SetZhenlongqijuLevel(3);
        double Read(string name) => new ExpressionEvaluator().Evaluate(
            new ExpressionParser().ParseExpression(name + "()"), environment).AsNumber("test");
        Assert.Equal(0d, Read("chest_used"));
        Assert.Equal(session.ChestService.GetCapacity(), Read("chest_capacity"));
        Assert.Equal(session.Config.MaxExternalSkillCount, Read("external_skill_limit"));
        Assert.Equal(session.Config.MaxInternalSkillCount, Read("internal_skill_limit"));
        Assert.Equal(1d, Read("trial_completed_count"));
        Assert.Equal(3d, Read("zhenlong_level"));
    }

    [Fact]
    public void CurrentTimeSlotUsesChineseEarthlyBranchName()
    {
        var session = new GameSession(new GameState(), TestContentFactory.CreateRepository());
        var expression = new ExpressionParser().ParseExpression("current_time_slot == '辰'");

        var result = new ExpressionEvaluator().Evaluate(
            expression,
            new GameExpressionEnvironment(session).Create());

        Assert.True(result.AsBoolean("test"));
    }

    [Fact]
    public void ChanceUsesInjectedRandomAndShortCircuitControlsConsumption()
    {
        var random = new RecordingRandom(.25);
        var session = new GameSession(new GameState(), TestContentFactory.CreateRepository(), randomService: random);
        var environment = new GameExpressionEnvironment(session).Create();
        var parser = new ExpressionParser();
        var evaluator = new ExpressionEvaluator();

        Assert.False(evaluator.Evaluate(parser.ParseExpression("false && chance(1)"), environment).AsBoolean("test"));
        Assert.Equal(0, random.DoubleCalls);
        Assert.True(evaluator.Evaluate(parser.ParseExpression("chance(0.5)"), environment).AsBoolean("test"));
        Assert.Equal(1, random.DoubleCalls);
    }

    [Theory]
    [InlineData(-0.01)]
    [InlineData(1.01)]
    public void ChanceRejectsOutOfRangeProbability(double probability)
    {
        var session = new GameSession(new GameState(), TestContentFactory.CreateRepository(), randomService: new RecordingRandom(.5));
        var expression = new ExpressionParser().ParseExpression($"chance({probability.ToString(System.Globalization.CultureInfo.InvariantCulture)})");
        Assert.Throws<ArgumentOutOfRangeException>(() => new ExpressionEvaluator().Evaluate(expression, new GameExpressionEnvironment(session).Create()));
    }

    [Fact]
    public void SkillLevelReturnsZeroWhenActiveCharacterDoesNotKnowSkill()
    {
        var state = new GameState();
        state.Party.AddMember(TestContentFactory.CreateCharacterInstance(
            "主角",
            TestContentFactory.CreateCharacterDefinition("主角")));
        var session = new GameSession(state, TestContentFactory.CreateRepository());
        var expression = new ExpressionParser().ParseExpression("skill_level('主角', '未学习武功')");

        var result = new ExpressionEvaluator().Evaluate(
            expression,
            new GameExpressionEnvironment(session).Create());

        Assert.Equal(0, result.AsNumber("test"));
    }

    [Fact]
    public void SkillLevelStillRejectsCharacterOutsideActiveParty()
    {
        var session = new GameSession(new GameState(), TestContentFactory.CreateRepository());
        var expression = new ExpressionParser().ParseExpression("skill_level('队外角色', '任意武功')");

        Assert.Throws<InvalidOperationException>(() => new ExpressionEvaluator().Evaluate(
            expression,
            new GameExpressionEnvironment(session).Create()));
    }

    [Fact]
    public void MapEventCompletedReadsExplicitMapLocationAndEventIds()
    {
        var state = new GameState();
        var session = new GameSession(state, TestContentFactory.CreateRepository());
        var expression = new ExpressionParser().ParseExpression(
            "map_event_completed('大地图', '黑木崖', '岳父')");
        var evaluator = new ExpressionEvaluator();
        var environment = new GameExpressionEnvironment(session).Create();

        Assert.False(evaluator.EvaluateBoolean(expression, environment, "test"));

        state.MapEventProgress.MarkCompleted("大地图", "黑木崖", "岳父");

        Assert.True(evaluator.EvaluateBoolean(expression, environment, "test"));
    }

    [Fact]
    public async Task ContextVariableCannotBeOverwrittenByAssignment()
    {
        var script = Game.StoryDsl.StoryCompiler.Compile("""
            # x
            item_target = 'other'
            """);
        var session = new GameSession(new GameState(), TestContentFactory.CreateRepository(storyScripts: [script]));
        var context = new StoryExecutionContext(new Dictionary<string, ExpressionValue> { ["item_target"] = ExpressionValue.FromString("hero") });
        await Assert.ThrowsAsync<InvalidOperationException>(() => session.StoryService.ExecuteAsync("x", context));
    }

    [Fact]
    public void ChestItemCountCountsStacksAndEquipmentInstancesAndWarnsOnUnknown()
    {
        var token = new Game.Core.Definitions.NormalItemDefinition
        {
            Id = "token_1",
            Name = "武令一",
            Type = ItemType.Utility,
            ConsumeOnUse = false,
        };
        var sword = TestContentFactory.CreateEquipment("sword_1", EquipmentSlotType.Weapon);
        var affix = new Game.Core.Affix.StatModifierAffix(StatType.Attack, Game.Core.Affix.ModifierValue.Add(10));
        var repository = TestContentFactory.CreateRepository(items: [token], equipment: [sword]);
        var state = new GameState();
        state.Chest.Inventory.AddItem(token, 3);
        state.Chest.Inventory.AddItem(sword, 1);
        state.Chest.Inventory.AddEquipmentInstance(state.EquipmentInstanceFactory.Create(sword, [affix]));

        var session = new GameSession(state, repository);
        var environment = new GameExpressionEnvironment(session).Create();
        var parser = new ExpressionParser();
        var evaluator = new ExpressionEvaluator();

        Assert.Equal(3d, evaluator.Evaluate(parser.ParseExpression("chest_item_count('token_1')"), environment).AsNumber("test"));
        Assert.Equal(2d, evaluator.Evaluate(parser.ParseExpression("chest_item_count('sword_1')"), environment).AsNumber("test"));
        Assert.Equal(0d, evaluator.Evaluate(parser.ParseExpression("chest_item_count('unknown_item')"), environment).AsNumber("test"));
    }

    [Fact]
    public async Task StoryCompletedCountTracksRepeatedCompletionsAndPersistsInSave()
    {
        var script = Game.StoryDsl.StoryCompiler.Compile("""
            # repeatable
            change_silver(1)
            """);
        var repository = TestContentFactory.CreateRepository(storyScripts: [script]);
        var session = new GameSession(new GameState(), repository);
        var environment = new GameExpressionEnvironment(session).Create();
        var parser = new ExpressionParser();
        var evaluator = new ExpressionEvaluator();
        var expression = parser.ParseExpression("story_completed_count('repeatable')");

        Assert.Equal(0d, evaluator.Evaluate(expression, environment).AsNumber("test"));

        await session.StoryService.ExecuteAsync("repeatable");
        Assert.Equal(1d, evaluator.Evaluate(expression, environment).AsNumber("test"));

        await session.StoryService.ExecuteAsync("repeatable");
        Assert.Equal(2d, evaluator.Evaluate(expression, environment).AsNumber("test"));

        var save = session.SaveGameService.CreateSave();
        var json = System.Text.Json.JsonSerializer.Serialize(save, Game.Core.Serialization.GameJson.Default);
        var restoredSave = System.Text.Json.JsonSerializer.Deserialize<Game.Core.Persistence.SaveGame>(
            json,
            Game.Core.Serialization.GameJson.Default)!;
        session.SaveGameService.LoadSave(restoredSave);

        Assert.Equal(2d, evaluator.Evaluate(expression, new GameExpressionEnvironment(session).Create()).AsNumber("test"));
        Assert.True(session.State.Story.IsStoryCompleted("repeatable"));
    }

    [Fact]
    public void HasAchievementAndCharacterNameResolveProfilePartyAndTemplates()
    {
        var heroDef = TestContentFactory.CreateCharacterDefinition("主角") with { Name = "默认主角" };
        var heroineDef = TestContentFactory.CreateCharacterDefinition("女主") with { Name = "默认女主" };
        var npcDef = TestContentFactory.CreateCharacterDefinition("南贤") with { Name = "南贤老叟" };
        var repository = TestContentFactory.CreateRepository(characters: [heroDef, heroineDef, npcDef]);

        var state = new GameState();
        var hero = TestContentFactory.CreateCharacterInstance("主角", heroDef);
        hero.Name = "烟雨随风";
        state.Party.AddMember(hero);

        var profile = new GameProfile();
        profile.UnlockAchievement("初出茅庐");

        var session = new GameSession(state, repository, initialProfile: profile);
        session.PartyService.RenameOrCreateReserve("女主", "玲兰");

        var environment = new GameExpressionEnvironment(session).Create();
        var parser = new ExpressionParser();
        var evaluator = new ExpressionEvaluator();

        Assert.True(evaluator.EvaluateBoolean(parser.ParseExpression("has_achievement('初出茅庐')"), environment, "test"));
        Assert.False(evaluator.EvaluateBoolean(parser.ParseExpression("has_achievement('天下第一')"), environment, "test"));
        Assert.Equal("烟雨随风", evaluator.Evaluate(parser.ParseExpression("character_name('主角')"), environment).AsString("test"));
        Assert.Equal("玲兰", evaluator.Evaluate(parser.ParseExpression("character_name('女主')"), environment).AsString("test"));
        Assert.Equal("南贤老叟", evaluator.Evaluate(parser.ParseExpression("character_name('南贤')"), environment).AsString("test"));
        Assert.Throws<InvalidOperationException>(() =>
            evaluator.Evaluate(parser.ParseExpression("character_name('未知角色')"), environment));
    }

    private sealed class RecordingRandom(double nextDouble) : IRandomService
    {
        public int DoubleCalls { get; private set; }
        public double NextDouble() { DoubleCalls++; return nextDouble; }
        public int Next(int minInclusive, int maxExclusive) => minInclusive;
    }
}
