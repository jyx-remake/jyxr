using Game.Application;
using Game.Core.Abstractions;
using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Definitions.Skills;
using Game.Core.Model;
using Game.Expressions;

namespace Game.Tests;

public sealed class BattleServiceTests
{
    [Fact]
    public void RegisteredRulesFollowBattleCreationAndSeeCurrentFields()
    {
        var session = CreateSession(CreateFixedPlayerBattle());
        session.RuntimeServices.Decorate<Game.Core.Battle.BattleRuleSet>(previous =>
            previous.Then("sample", c => c.Kind == Game.Core.Battle.BattleRuleValue.Movement &&
                c.BattleId == "fixed_player" && ReferenceEquals(c.Fields, session.State.Story.Fields)
                ? 9 : c.Value), "sample");
        var state = session.BattleService.BuildBattleState(new OrdinaryBattleRequest("fixed_player", []));
        Assert.Equal(9, state.Units[0].MovePower);
    }

    private sealed class FixedFormula : IBattleFormula
    {
        public int EvasionChecks { get; private set; }
        public int Corrections { get; private set; }
        public bool Evades(BattleDamageContext context, IRandomService random) { EvasionChecks++; return true; }
        public bool CorrectMiss(BattleDamageContext context, IRandomService random) { Corrections++; return true; }

        public BattleDamageCalculationContext Prepare(BattleDamageContext input) =>
            new(input.Source, input.Target, input.Skill) { AttackLow = 37 };

        public BattleDamageResult Resolve(BattleDamageCalculationContext context, IRandomService? random) =>
            new((int)context.AttackLow + (random == null ? 0 : 1), false, 0, 0);
    }

    [Fact]
    public void ReplacedFormulaIsScopedToOneSessionAndUsedForPreviewAndExecution()
    {
        var session = CreateSession(CreateFixedPlayerBattle());
        var formula = new FixedFormula();
        session.RuntimeServices.Replace<IBattleFormula>(formula, "custom");
        var state = session.BattleService.BuildBattleState(new OrdinaryBattleRequest("fixed_player", []));
        var hero = state.Units[0];
        hero.Character.SetExternalSkillState(TestContentFactory.CreateExternalSkill("formula",powerBase:2,castSize:40),1,0,true);
        var skill = hero.Character.ExternalSkills.Single(k => k.Id == "formula");
        var input = new BattleDamageContext(hero, state.Units[1], skill);
        var calculator = new BattleDamageCalculator();
        Assert.Equal(37, calculator.EstimateSkillDamage(input).Amount);
        Assert.Equal(38, calculator.CalculateSkillDamage(input).Amount);
        var engine = new BattleEngine();
        hero.ActionGauge = 100;
        Assert.True(engine.BeginAction(state, hero.Id).Success);
        Assert.True(engine.CastSkill(state, hero.Id, skill, state.Units[1].Position).Success);
        Assert.Equal((1,1), (formula.EvasionChecks, formula.Corrections));
        var other = CreateSession(CreateFixedPlayerBattle());
        Assert.IsType<StandardBattleFormula>(other.RuntimeServices.GetRequired<IBattleFormula>());
    }

    private const string ZhenlongWeaponId = "zhenlong_weapon";
    private const string ZhenlongArmorId = "zhenlong_armor";
    private const string ZhenlongAccessoryId = "zhenlong_accessory";

    [Fact]
    public void BuildBattleState_AllowsFixedPlayerBattleWithoutSelectedCharacters()
    {
        var session = CreateSession(CreateFixedPlayerBattle());

        var state = session.BattleService.BuildBattleState(new OrdinaryBattleRequest("fixed_player", []));

        Assert.Contains(state.Units, unit => unit.Team == 1 && unit.Character.Definition.Id == "shadow");
        Assert.Contains(state.Units, unit => unit.Team == 2 && unit.Character.Definition.Id == "enemy");
        Assert.Equal(BattleGridDimensions.DefaultWidth, state.Grid.Width);
        Assert.Equal(BattleGridDimensions.DefaultHeight, state.Grid.Height);
    }

    [Fact]
    public void BuildBattleState_UsesConfiguredGameConfigGridAndAllowsBattleOverride()
    {
        var config = new GameConfig { BattleGrid = new BattleGridDimensions(15, 6) };
        var configSizedBattle = new BattleDefinition
        {
            Id = "wide_battle",
            Name = "wide_battle",
            Background = "battle_bg/test",
            Participants =
            [
                CreateParticipant(team: 1, x: 1, y: 1, characterId: "shadow"),
                CreateParticipant(team: 2, x: 14, y: 5, characterId: "enemy"),
            ],
        };
        var wideSession = CreateSession(configSizedBattle, config);
        var wideState = wideSession.BattleService.BuildBattleState(new OrdinaryBattleRequest("wide_battle", []));
        Assert.Equal(15, wideState.Grid.Width);
        Assert.Equal(6, wideState.Grid.Height);

        var overriddenSmaller = configSizedBattle with
        {
            Id = "small_override",
            Grid = new BattleGridDimensions(8, 3),
            Participants =
            [
                CreateParticipant(team: 1, x: 0, y: 0, characterId: "shadow"),
                CreateParticipant(team: 2, x: 7, y: 2, characterId: "enemy"),
            ],
        };
        var smallSession = CreateSession(overriddenSmaller, config);
        var smallState = smallSession.BattleService.BuildBattleState(new OrdinaryBattleRequest("small_override", []));
        Assert.Equal(8, smallState.Grid.Width);
        Assert.Equal(3, smallState.Grid.Height);

        var overriddenLarger = configSizedBattle with
        {
            Id = "large_override",
            Grid = new BattleGridDimensions(18, 7),
            Participants =
            [
                CreateParticipant(team: 1, x: 1, y: 1, characterId: "shadow"),
                CreateParticipant(team: 2, x: 17, y: 6, characterId: "enemy"),
            ],
        };
        var largeSession = CreateSession(overriddenLarger, new GameConfig());
        var largeState = largeSession.BattleService.BuildBattleState(new OrdinaryBattleRequest("large_override", []));
        Assert.Equal(18, largeState.Grid.Width);
        Assert.Equal(7, largeState.Grid.Height);
    }

    [Fact]
    public void BuildBattleState_Throws_WhenBattleHasNoPlayerTeamUnit()
    {
        var session = CreateSession(CreateEnemyOnlyBattle());

        var exception = Assert.Throws<InvalidOperationException>(
            () => session.BattleService.BuildBattleState(new OrdinaryBattleRequest("enemy_only", [])));
        Assert.Contains("enemy_only", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RecordDefeatedEnemies_CountsOnlyDefeatedNonPlayerUnitsAndPublishesOnce()
    {
        var session = CreateSession(CreateKillStatsBattle());
        var publishedEvents = new List<object>();
        session.Events.SubscribeAll(publishedEvents.Add);
        var state = session.BattleService.BuildBattleState(new OrdinaryBattleRequest("kill_stats", []));
        var player = Assert.Single(state.Units.Where(unit => unit.Team == 1));
        var enemies = state.Units.Where(unit => unit.Team == 2).ToArray();
        player.TakeDamage(player.Hp);
        enemies[0].TakeDamage(enemies[0].Hp);
        enemies[1].TakeDamage(enemies[1].Hp);

        session.BattleService.RecordDefeatedEnemies(state);

        Assert.Equal(2, session.Profile.KillCount);
        Assert.Single(publishedEvents.OfType<ProfileChangedEvent>());
    }

    [Fact]
    public void RecordDefeatedEnemies_DoesNotChangeProfileWhenNoEnemyIsDefeated()
    {
        var session = CreateSession(CreateFixedPlayerBattle());
        var publishedEvents = new List<object>();
        session.Events.SubscribeAll(publishedEvents.Add);
        var state = session.BattleService.BuildBattleState(new OrdinaryBattleRequest("fixed_player", []));

        session.BattleService.RecordDefeatedEnemies(state);

        Assert.Equal(0, session.Profile.KillCount);
        Assert.Empty(publishedEvents.OfType<ProfileChangedEvent>());
    }

    [Fact]
    public void BuildBattleState_ZhenlongqijuUsesCrazyBattleDifficulty()
    {
        var session = CreateSession(
            CreateFixedPlayerBattle(),
            CreateConfigWithoutEnemyRandomTalents());

        var state = session.BattleService.BuildBattleState(new ZhenlongqijuBattleRequest("fixed_player", [], 0));

        Assert.Equal(GameDifficulty.Crazy, state.RuleSettings.Difficulty);
        Assert.True(state.RuleSettings.EnableDifficultyDamageScaling);
        Assert.True(state.RuleSettings.EnableDifficultyItemCooldownRules);
        Assert.False(state.RuleSettings.EnableRoundEnemyAttackDefenceScaling);
    }

    [Theory]
    [InlineData(5, 100, 120, 10100, 10120)]
    [InlineData(10, 100, 120, 20200, 20240)]
    public void BuildBattleState_ZhenlongqijuAppliesLegacyHpMpFormula(
        int level,
        int baseHp,
        int baseMp,
        int expectedHp,
        int expectedMp)
    {
        var enemy = TestContentFactory.CreateCharacterDefinition(
            "enemy",
            stats: new Dictionary<StatType, int>
            {
                [StatType.MaxHp] = baseHp,
                [StatType.MaxMp] = baseMp,
            });
        var session = CreateSession(
            CreateFixedPlayerBattle(),
            CreateConfigWithoutEnemyRandomTalents(),
            enemyDefinition: enemy);

        var state = session.BattleService.BuildBattleState(new ZhenlongqijuBattleRequest("fixed_player", [], level));
        var poweredEnemy = Assert.Single(state.Units.Where(unit => unit.Team == 2)).Character;

        Assert.Equal(expectedHp, poweredEnemy.GetBaseStat(StatType.MaxHp));
        Assert.Equal(expectedMp, poweredEnemy.GetBaseStat(StatType.MaxMp));
    }

    [Fact]
    public void BuildBattleState_ZhenlongqijuRollsSkillLevelBonusPerSkill()
    {
        var externalSkills = Enumerable.Range(0, 20)
            .Select(index => TestContentFactory.CreateExternalSkill($"external_{index}"))
            .ToArray();
        var internalSkills = Enumerable.Range(0, 20)
            .Select(index => TestContentFactory.CreateInternalSkill($"internal_{index}"))
            .ToArray();
        var enemy = TestContentFactory.CreateCharacterDefinition(
            "enemy",
            externalSkills: externalSkills
                .Select(skill => new InitialExternalSkillEntryDefinition(skill, Level: 1))
                .ToArray(),
            internalSkills: internalSkills
                .Select(skill => new InitialInternalSkillEntryDefinition(skill, Level: 1))
                .ToArray());
        var session = CreateSession(
            CreateFixedPlayerBattle(),
            CreateConfigWithoutEnemyRandomTalents(),
            enemyDefinition: enemy);

        var state = session.BattleService.BuildBattleState(new ZhenlongqijuBattleRequest("fixed_player", [], 15));
        var poweredEnemy = Assert.Single(state.Units.Where(unit => unit.Team == 2)).Character;
        var bonuses = poweredEnemy.ExternalSkills.Select(skill => skill.Level - 1)
            .Concat(poweredEnemy.InternalSkills.Select(skill => skill.Level - 1))
            .ToArray();

        Assert.All(bonuses, bonus => Assert.InRange(bonus, 3, 5));
        Assert.True(bonuses.Distinct().Count() > 1);
    }

    [Fact]
    public void BuildBattleState_ZhenlongqijuReplacesEnemyEquipmentWithConfiguredRandomSet()
    {
        var oldWeapon = TestContentFactory.CreateEquipment("old_weapon", EquipmentSlotType.Weapon);
        var enemy = TestContentFactory.CreateCharacterDefinition(
            "enemy",
            equipment: [oldWeapon]);
        var session = CreateSession(
            CreateFixedPlayerBattle(),
            CreateConfigWithoutEnemyRandomTalents(),
            enemyDefinition: enemy,
            equipment: [oldWeapon]);

        var state = session.BattleService.BuildBattleState(new ZhenlongqijuBattleRequest("fixed_player", [], 1));
        var poweredEnemy = Assert.Single(state.Units.Where(unit => unit.Team == 2)).Character;

        Assert.Equal(
            [EquipmentSlotType.Weapon, EquipmentSlotType.Armor, EquipmentSlotType.Accessory],
            poweredEnemy.EquippedItems.Keys.OrderBy(static slot => slot).ToArray());
        Assert.Equal(ZhenlongWeaponId, poweredEnemy.GetEquipment(EquipmentSlotType.Weapon)?.Definition.Id);
        Assert.Equal(ZhenlongArmorId, poweredEnemy.GetEquipment(EquipmentSlotType.Armor)?.Definition.Id);
        Assert.Equal(ZhenlongAccessoryId, poweredEnemy.GetEquipment(EquipmentSlotType.Accessory)?.Definition.Id);
        Assert.DoesNotContain(
            poweredEnemy.EquippedItems.Values,
            equipment => string.Equals(equipment.Definition.Id, oldWeapon.Id, StringComparison.Ordinal));
        Assert.All(poweredEnemy.EquippedItems.Values, equipment => Assert.Equal(4, equipment.ExtraAffixes.Count));
    }

    [Theory]
    [InlineData("weapon")]
    [InlineData("armor")]
    [InlineData("accessory")]
    public void BuildBattleState_ZhenlongqijuThrows_WhenConfiguredEnemyEquipmentSlotPoolIsEmpty(
        string slotId)
    {
        var slotType = new EquipmentSlotType(slotId);
        var config = CreateConfigWithoutEnemyRandomTalents(
            weaponIds: slotType == EquipmentSlotType.Weapon ? [] : null,
            armorIds: slotType == EquipmentSlotType.Armor ? [] : null,
            accessoryIds: slotType == EquipmentSlotType.Accessory ? [] : null);
        var session = CreateSession(CreateFixedPlayerBattle(), config);

        var exception = Assert.Throws<InvalidOperationException>(
            () => session.BattleService.BuildBattleState(new ZhenlongqijuBattleRequest("fixed_player", [], 1)));

        Assert.Contains("Zhenlongqiju enemy equipment", exception.Message, StringComparison.Ordinal);
        Assert.Contains(slotType.ToString(), exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("weapon", "armor")]
    [InlineData("armor", "accessory")]
    [InlineData("accessory", "weapon")]
    public void BuildBattleState_ZhenlongqijuThrows_WhenConfiguredEnemyEquipmentSlotTypeMismatches(
        string expectedId,
        string actualId)
    {
        var expectedSlotType = new EquipmentSlotType(expectedId);
        var actualSlotType = new EquipmentSlotType(actualId);
        var wrongEquipment = TestContentFactory.CreateEquipment("wrong_slot_equipment", actualSlotType);
        var wrongIds = new[] { wrongEquipment.Id };
        var config = CreateConfigWithoutEnemyRandomTalents(
            weaponIds: expectedSlotType == EquipmentSlotType.Weapon ? wrongIds : null,
            armorIds: expectedSlotType == EquipmentSlotType.Armor ? wrongIds : null,
            accessoryIds: expectedSlotType == EquipmentSlotType.Accessory ? wrongIds : null);
        var session = CreateSession(
            CreateFixedPlayerBattle(),
            config,
            equipment: [wrongEquipment]);

        var exception = Assert.Throws<InvalidOperationException>(
            () => session.BattleService.BuildBattleState(new ZhenlongqijuBattleRequest("fixed_player", [], 1)));

        Assert.Contains(wrongEquipment.Id, exception.Message, StringComparison.Ordinal);
        Assert.Contains(expectedSlotType.ToString(), exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildBattleState_AppliesConfiguredAndBattleOverrideBlockedCells()
    {
        var config = new GameConfig
        {
            EnemyRandomTalentIds = [],
            EnemyRandomTalentCrazy1Ids = [],
            EnemyRandomTalentCrazy2Ids = [],
            EnemyRandomTalentCrazy3Ids = [],
            BattleGrid = new BattleGridDimensions(21, 9),
            BattleBlockedCells = [new GridPosition(20, 0), new GridPosition(19, 1)],
        };
        var defaultBattle = CreateFixedPlayerBattle();
        var defaultSession = CreateSession(defaultBattle, config);
        var defaultState = defaultSession.BattleService.BuildBattleState(new OrdinaryBattleRequest("fixed_player", []));

        Assert.True(defaultState.Grid.IsBlocked(new GridPosition(20, 0)));
        Assert.True(defaultState.Grid.IsBlocked(new GridPosition(19, 1)));
        Assert.False(defaultState.Grid.IsBlocked(new GridPosition(5, 5)));

        var overrideBattle = defaultBattle with
        {
            BlockedCells = [new GridPosition(5, 5)],
        };
        var overrideSession = CreateSession(overrideBattle, config);
        var overrideState = overrideSession.BattleService.BuildBattleState(new OrdinaryBattleRequest("fixed_player", []));

        Assert.False(overrideState.Grid.IsBlocked(new GridPosition(20, 0)));
        Assert.True(overrideState.Grid.IsBlocked(new GridPosition(5, 5)));
    }

    [Fact]
    public void ApplyPlayerBattleCarryover_RestoresPartyResourcesWhenBattleIsTrainingMode()
    {
        var heroDefinition = TestContentFactory.CreateCharacterDefinition(
            Party.HeroCharacterId,
            stats: new Dictionary<StatType, int>
            {
                [StatType.MaxHp] = 200,
                [StatType.MaxMp] = 120,
            });
        var trainingBattle = new BattleDefinition
        {
            Id = "training_dummy",
            Name = "练级木头人",
            Background = "battle_bg/test",
            TrainingMode = true,
            Participants =
            [
                new BattleParticipantDefinition { Position = new GridPosition(1, 1), Team = 1, Facing = 1, PartyIndex = 0 },
                CreateParticipant(team: 2, x: 4, y: 1, characterId: "enemy"),
            ],
        };
        var session = CreateSession(trainingBattle, CreateConfigWithoutEnemyRandomTalents(), shadowDefinition: heroDefinition);
        var hero = TestContentFactory.CreateCharacterInstance(Party.HeroCharacterId, heroDefinition);
        hero.ApplyBattleCarryover(hp: 35, mp: 10, rage: 4);
        var party = new Party();
        party.AddMember(hero);
        session.State.SetParty(party);

        var state = session.BattleService.BuildBattleState(new OrdinaryBattleRequest("training_dummy", [Party.HeroCharacterId]));
        var heroUnit = Assert.Single(state.Units.Where(unit => unit.Team == 1));
        heroUnit.TakeDamage(20);

        session.BattleService.ApplyPlayerBattleCarryover(state);

        Assert.Equal(200, hero.CurrentHp);
        Assert.Equal(120, hero.CurrentMp);
        Assert.Equal(0, hero.CurrentRage);
    }

    private static GameSession CreateSession(
        BattleDefinition battle,
        GameConfig? config = null,
        CharacterDefinition? shadowDefinition = null,
        CharacterDefinition? enemyDefinition = null,
        IReadOnlyList<EquipmentDefinition>? equipment = null)
    {
        var shadow = shadowDefinition ?? TestContentFactory.CreateCharacterDefinition("shadow");
        var enemy = enemyDefinition ?? TestContentFactory.CreateCharacterDefinition("enemy");
        var repository = TestContentFactory.CreateRepository(
            characters: [shadow, enemy],
            equipment: CreateZhenlongEquipment().Concat(equipment ?? []).ToArray(),
            equipmentRandomAffixTables: [CreateZhenlongEquipmentAffixTable()],
            battles: [battle]);
        return new GameSession(new GameState(), repository, config: config);
    }

    private static GameConfig CreateConfigWithoutEnemyRandomTalents(
        IReadOnlyList<string>? weaponIds = null,
        IReadOnlyList<string>? armorIds = null,
        IReadOnlyList<string>? accessoryIds = null) =>
        new()
        {
            EnemyRandomTalentIds = [],
            EnemyRandomTalentCrazy1Ids = [],
            EnemyRandomTalentCrazy2Ids = [],
            EnemyRandomTalentCrazy3Ids = [],
            ZhenlongWeaponRewardIds = (weaponIds ?? [ZhenlongWeaponId]).ToList(),
            ZhenlongArmorRewardIds = (armorIds ?? [ZhenlongArmorId]).ToList(),
            ZhenlongAccessoryRewardIds = (accessoryIds ?? [ZhenlongAccessoryId]).ToList(),
        };

    private static IReadOnlyList<EquipmentDefinition> CreateZhenlongEquipment() =>
        [
            TestContentFactory.CreateEquipment(ZhenlongWeaponId, EquipmentSlotType.Weapon),
            TestContentFactory.CreateEquipment(ZhenlongArmorId, EquipmentSlotType.Armor),
            TestContentFactory.CreateEquipment(ZhenlongAccessoryId, EquipmentSlotType.Accessory),
        ];

    private static EquipmentRandomAffixTableDefinition CreateZhenlongEquipmentAffixTable() =>
        new()
        {
            Id = "zhenlong",
            When = Expr("true"),
            Options =
            [
                new EquipmentRandomAffixOptionDefinition
                {
                    Kind = EquipmentRandomAffixKind.Accuracy,
                    Weight = 1,
                    Ranges = [Range("1", "1")],
                },
                new EquipmentRandomAffixOptionDefinition
                {
                    Kind = EquipmentRandomAffixKind.CritMult,
                    Weight = 1,
                    Ranges = [Range("1", "1")],
                },
                new EquipmentRandomAffixOptionDefinition
                {
                    Kind = EquipmentRandomAffixKind.Lifesteal,
                    Weight = 1,
                    Ranges = [Range("1", "1")],
                },
                new EquipmentRandomAffixOptionDefinition
                {
                    Kind = EquipmentRandomAffixKind.AntiDebuff,
                    Weight = 1,
                    Ranges = [Range("1", "1")],
                },
            ],
        };

    private static ParsedExpression Expr(string source) => new ExpressionParser().ParseExpression(source);

    private static EquipmentRandomAffixRangeDefinition Range(string min, string max) => new()
    {
        Min = Expr(min),
        Max = Expr(max),
    };

    private static BattleDefinition CreateFixedPlayerBattle() =>
        new()
        {
            Id = "fixed_player",
            Name = "fixed_player",
            Background = "battle_bg/test",
            Participants =
            [
                CreateParticipant(team: 1, x: 1, y: 1, characterId: "shadow"),
                CreateParticipant(team: 2, x: 2, y: 1, characterId: "enemy"),
            ],
        };

    private static BattleDefinition CreateEnemyOnlyBattle() =>
        new()
        {
            Id = "enemy_only",
            Name = "enemy_only",
            Background = "battle_bg/test",
            Participants =
            [
                CreateParticipant(team: 2, x: 2, y: 1, characterId: "enemy"),
            ],
        };

    private static BattleDefinition CreateKillStatsBattle() =>
        new()
        {
            Id = "kill_stats",
            Name = "kill_stats",
            Background = "battle_bg/test",
            Participants =
            [
                CreateParticipant(team: 1, x: 1, y: 1, characterId: "shadow"),
                CreateParticipant(team: 2, x: 2, y: 1, characterId: "enemy"),
                CreateParticipant(team: 2, x: 3, y: 1, characterId: "enemy"),
                CreateParticipant(team: 2, x: 4, y: 1, characterId: "enemy"),
            ],
        };

    private static BattleParticipantDefinition CreateParticipant(
        int team,
        int x,
        int y,
        string characterId) =>
        new()
        {
            Position = new GridPosition(x, y),
            Team = team,
            Facing = team == 1 ? 1 : 0,
            CharacterId = characterId,
        };
}
