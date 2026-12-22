using Game.Content.Loading;
using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Definitions.Skills;
using Game.Core.Model;
using Game.Core.Model.Character;

namespace Game.Tests;

public sealed class BattleAiProfileTests
{
    [Fact]
    public void Load_ResolvesCharacterAndValidatesWeightsAndSkills()
    {
        var repo = new JsonContentLoader().LoadFromPackage(new ContentPackage
        {
            Characters = [new CharacterDefinition("hero", "hero", new Dictionary<StatType, int>(),
                [], [], [], [], AiProfile: "personal")],
            BattleAiProfiles = [new("personal", "狂战", Survival: 80)]
        });
        Assert.Equal(9, repo.BattleAiProfiles.Count);
        var style = repo.GetCharacter("hero").BattleStyle;
        Assert.Equal("personal", style.Id);
        Assert.Equal(100, style.Attack);
        Assert.Equal(80, style.Survival);

        BattleAiProfileDefinition[] invalid =
        [
            new("均衡"), new("x", "不存在"), new("x", Attack: -1), new("x", RestHpPercent: 101),
            new("x", PreferredDistance: 14),
            new("x", SkillPreferences: new Dictionary<string, double> { ["missing"] = 2 }),
            new("x", WeaponPreferences: new Dictionary<WeaponType, double> { [WeaponType.Jianfa] = 0 })
        ];
        foreach (var d in invalid)
            Assert.Throws<InvalidOperationException>(() => new JsonContentLoader()
                .LoadFromPackage(new ContentPackage { BattleAiProfiles = [d] }));
    }

    [Fact]
    public void UnknownCharacterAndParticipantReferencesFailBeforeBattle()
    {
        var loader = new JsonContentLoader();
        Assert.Throws<InvalidOperationException>(() => loader.LoadFromPackage(new ContentPackage
        {
            Characters = [new CharacterDefinition("hero", "hero", new Dictionary<StatType, int>(),
                [], [], [], [], AiProfile: "unknown")]
        }));
        var battle = new BattleDefinition
        {
            Id = "test", Name = "test", Background = "battle_bg/test",
            Participants = [new() { Position = new(0, 0), AiProfile = "missing" }]
        };
        Assert.Contains("missing", Assert.Throws<InvalidOperationException>(() =>
            loader.LoadFromPackage(new ContentPackage { Battles = [battle] })).Message);
    }

    [Theory]
    [InlineData("狂战", 1)]
    [InlineData("游斗", 3)]
    public void SameSkills_DifferentDistance(string style, int distance)
    {
        var actor = Fighter("a", 1, 2, 1, Style(style), [Strike("strike")]);
        var enemy = Fighter("e", 2, 4, 1);
        var (state, agent) = Start(actor, enemy);
        var plan = agent.Decide(state, actor.Id);
        Assert.Equal(distance, plan.MoveDestination.ManhattanDistanceTo(enemy.Position));
        Assert.Equal("strike", plan.MainAction.SkillId);
    }

    [Fact]
    public void ExplanationAndExecutionAgree_PreferenceObeysCooldownAndPlayerOrders()
    {
        var style = Style("均衡") with
        {
            SkillPreferences = new Dictionary<string, double> { ["sword"] = 3 },
            WeaponPreferences = new Dictionary<WeaponType, double> { [WeaponType.Jianfa] = .1 }
        };
        var actor = Fighter("a", 1, 2, 1, style, [Strike("fist"), Strike("sword") with { Type = WeaponType.Jianfa }]);
        var enemy = Fighter("e", 2, 4, 1);
        var (state, agent) = Start(actor, enemy);
        var first = agent.Explain(state, actor.Id)[0];
        Assert.Equal(3, first.Candidate.Preference);
        Assert.Equal("sword", first.Candidate.Plan.MainAction.SkillId);
        Assert.True(first.Score.Preference > 0);
        Assert.Equal(first.Candidate.Plan, agent.Decide(state, actor.Id));
        Assert.Equal(new GridPosition(2, 1), actor.Position);
        actor.SetAiType(BattleAiType.Basic);
        Assert.Equal("fist", agent.Decide(state, actor.Id).MainAction.SkillId);
        actor.SetAiType(BattleAiType.Autonomous);
        actor.Character.GetExternalSkills().Single(s => s.Id == "sword").CurrentCooldown = 2;
        Assert.DoesNotContain(agent.Explain(state, actor.Id), o => o.Candidate.Plan.MainAction.SkillId == "sword");
        Assert.Equal("fist", agent.Decide(state, actor.Id).MainAction.SkillId);
    }

    [Fact]
    public void FormPreference_FallsBackToSourceThenWeapon()
    {
        var skill = Strike("source") with
        {
            FormSkills = [new("form", "form", "", null, 1, 0, new(), null, 1, "", "", [])]
        };
        var actor = Fighter("a", 1, 2, 1, skills: [skill]);
        var form = actor.Character.GetExternalSkills().Single().GetFormSkills().Single();
        var skills = new Dictionary<string, double>();
        var p = Style("均衡") with
        {
            WeaponPreferences = new Dictionary<WeaponType, double> { [WeaponType.Quanzhang] = 2 },
            SkillPreferences = skills
        };
        Assert.Equal(2, p.Preference(form));
        skills["source"] = 3;
        Assert.Equal(3, p.Preference(form));
        skills["form"] = 4;
        Assert.Equal(4, p.Preference(form));
    }

    [Fact]
    public void Support_HealsWoundedAllyOverAttack_NeverHealsEnemyOrFullTeam()
    {
        var heal = Special("heal", SpecialSkillIntent.Support,
            new AddHpBattleEffectDefinition(new TargetBattleUnitSelectorDefinition(), 800));
        var actor = Fighter("a", 1, 2, 1, Style("辅助"), [Strike("hit")], [heal]);
        var ally = Fighter("ally", 1, 3, 2);
        var enemy = Fighter("enemy", 2, 4, 1);
        var (state, agent) = Start(actor, enemy, ally);
        Assert.DoesNotContain(agent.Explain(state, actor.Id), o => o.Candidate.IsSupport);
        ally.TakeDamage(850);
        enemy.TakeDamage(400);
        var options = agent.Explain(state, actor.Id);
        Assert.Equal("heal", options[0].Candidate.Plan.MainAction.SkillId);
        Assert.Equal(ally.Position, options[0].Candidate.Plan.MainAction.TargetPosition);
        Assert.All(options.Where(o => o.Candidate.IsSupport), o =>
            Assert.Equal(ally.Position, o.Candidate.Plan.MainAction.TargetPosition));
        actor.SetAiType(BattleAiType.AttackOnly);
        Assert.Equal("hit", agent.Decide(state, actor.Id).MainAction.SkillId);
    }

    [Fact]
    public void ProjectedSelf_UsesDestinationWhileLeavingBoardUntouched()
    {
        var actor = Fighter("a", 1, 2, 1, Style("辅助"), specials:
            [Special("heal", SpecialSkillIntent.Support,
                new AddHpBattleEffectDefinition(new TargetBattleUnitSelectorDefinition(), 400))]);
        actor.TakeDamage(500);
        var (state, agent) = Start(actor, Fighter("e", 2, 5, 1));
        var options = agent.Explain(state, actor.Id).Where(o => o.Candidate.IsSupport).ToArray();
        Assert.Contains(options, o => o.Candidate.Plan.MoveDestination != actor.Position);
        Assert.All(options, o => Assert.Equal(o.Candidate.Plan.MoveDestination,
            o.Candidate.Plan.MainAction.TargetPosition));
        Assert.Equal(new GridPosition(2, 1), actor.Position);
        Assert.Equal(500, actor.Hp);
    }

    [Fact]
    public void Control_ValuesGaugeLossOnlyWhenEnemyHasGauge()
    {
        var actor = Fighter("a", 1, 2, 1, Style("控制"), [Strike("hit")],
            [Special("slow", SpecialSkillIntent.Offensive,
                new SetActionGaugeBattleEffectDefinition(new TargetBattleUnitSelectorDefinition(), 0))]);
        var enemy = Fighter("e", 2, 4, 1);
        var (state, agent) = Start(actor, enemy);
        Assert.Equal("hit", agent.Decide(state, actor.Id).MainAction.SkillId);
        enemy.ActionGauge = 99;
        Assert.Equal("slow", agent.Decide(state, actor.Id).MainAction.SkillId);
        Assert.Equal(99, enemy.ActionGauge);
        actor.SetAiType(BattleAiType.AttackOnly);
        Assert.Equal("hit", agent.Decide(state, actor.Id).MainAction.SkillId);
    }

    [Fact]
    public void EmptySupportDoesNotConsumeAnActionAndAutonomousSurvivesRoundTrip()
    {
        var actor = Fighter("a", 1, 2, 1, Style("辅助"), specials:
            [Special("empty", SpecialSkillIntent.Support,
                new AddRageBattleEffectDefinition(new SelfBattleUnitSelectorDefinition(), 0))]);
        var (state, agent) = Start(actor, Fighter("e", 2, 5, 1));
        Assert.All(agent.Explain(state, actor.Id), option =>
            Assert.Equal(BattleMainActionKind.Rest, option.Candidate.Plan.MainAction.Kind));
        var record = CharacterMapper.ToRecord(actor.Character);
        Assert.Equal(BattleAiType.Autonomous, record.AiType);
        var repo = TestContentFactory.CreateRepository(characters: [actor.Character.Definition],
            specialSkills: actor.Character.Definition.SpecialSkills);
        Assert.Equal(BattleAiType.Autonomous, CharacterMapper.FromRecord(record, repo).AiType);
    }

    [Fact]
    public void AssassinFinishesWoundedTargetAndConservationPrefersCheaperEqualAttack()
    {
        var actor = Fighter("a", 1, 3, 1, Style("刺客"), [Strike("expensive") with
            { Cost = new SkillCostDefinition(200) }, Strike("free")]);
        var wounded = Fighter("wounded", 2, 5, 1);
        wounded.TakeDamage(990);
        var (state, agent) = Start(actor, wounded, Fighter("healthy", 2, 1, 1));
        var plan = agent.Decide(state, actor.Id);
        Assert.Equal(wounded.Position, plan.MainAction.TargetPosition);
        Assert.Equal("free", plan.MainAction.SkillId);
    }

    [Fact]
    public void Guard_RecognizesThreatsToAllyAndAvoidsStandingInReach()
    {
        var actor = Fighter("a", 1, 3, 1, Style("护卫"), [Strike("hit")]);
        var ally = Fighter("ally", 1, 5, 2);
        var enemy = Fighter("threat", 2, 5, 1, skills: [Strike("short") with
            { Targeting = new(CastSize: 1, ImpactType: SkillImpactType.Single) }]);
        var (state, agent) = Start(actor, enemy, ally, Fighter("other", 2, 1, 1));
        var options = agent.Explain(state, actor.Id);
        Assert.Contains(options, o => o.Score.Danger < 0);
        Assert.Equal(enemy.Position, options[0].Candidate.Plan.MainAction.TargetPosition);
        Assert.True(options[0].Score.Protection > 0);
        Assert.Equal(0, options[0].Score.Danger);
    }

    private static BattleAiProfile Style(string id) => BattleAiProfile.Templates.Single(p => p.Id == id);
    private static ExternalSkillDefinition Strike(string id) =>
        TestContentFactory.CreateExternalSkill(id, powerBase: 3, castSize: 3, impactType: SkillImpactType.Single);
    private static SpecialSkillDefinition Special(string id, SpecialSkillIntent intent, BattleEffectDefinition effect) =>
        new(id, id, "", intent, "", 0, new(), new(true, true, CastSize: 4, ImpactType: SkillImpactType.Single),
            "", "", null, [], [effect]);

    private static BattleUnit Fighter(string id, int team, int x, int y, BattleAiProfile? style = null,
        ExternalSkillDefinition[]? skills = null, SpecialSkillDefinition[]? specials = null)
    {
        var def = TestContentFactory.CreateCharacterDefinition(id,
            stats: new Dictionary<StatType, int> { [StatType.MaxHp] = 1000, [StatType.MaxMp] = 300 },
            externalSkills: skills?.Select(s => new InitialExternalSkillEntryDefinition(s)).ToArray(),
            specialSkills: specials);
        return new BattleUnit(id, TestContentFactory.CreateCharacterInstance(id, def), team, new(x, y))
            { BattleStyle = style ?? BattleAiProfile.Balanced };
    }

    private static (BattleState, BasicEnemyBattleAgent) Start(BattleUnit actor, params BattleUnit[] others)
    {
        actor.ActionGauge = 100;
        var state = new BattleState(new BattleGrid(11, 4), [actor, ..others]);
        var engine = new BattleEngine();
        Assert.True(engine.BeginAction(state, actor.Id).Success);
        return (state, new BasicEnemyBattleAgent(new BattleTurnCandidateGenerator(engine),
            new BattleAiPolicyResolver(_ => 10)));
    }
}
