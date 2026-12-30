using Game.Application;
using Game.Core.Battle;
using Game.Core.Model;
using Game.Core.Model.Skills;

namespace Game.Tests;

public sealed partial class BattleEngineTests
{
    [Fact]
    public void UnitVariableReadsAreIsolatedByBattleAndUnit()
    {
        var hero = CreateUnit("hero", 1, new(0, 0));
        var other = CreateUnit("other", 1, new(1, 0));
        var state = new BattleState(new BattleGrid(4, 4), [hero, other]);
        state.Variables[(hero.Id, "counter")] = 7;
        Assert.Equal(7, state.ReadUnitVariable(hero, "counter"));
        Assert.Equal(0, state.ReadUnitVariable(other, "counter"));
        var foreign = CreateUnit("hero", 1, new(0, 0));
        Assert.Throws<InvalidOperationException>(() => state.ReadUnitVariable(foreign, "counter"));
        Assert.Equal(0, new BattleState(new BattleGrid(4, 4), [foreign]).ReadUnitVariable(foreign, "counter"));
    }

    [Fact]
    public void LegendChanceRuleSeesEligibleCandidateAndLiveCaster()
    {
        var hero = CreateUnit("hero", 1, new(0, 0));
        hero.Character.SetExternalSkillState(TestContentFactory.CreateExternalSkill("strike"), 1, 0, true);
        var skill = hero.Character.ExternalSkills.Single();
        var candidate = new Game.Core.Definitions.Skills.LegendSkillDefinition(
            Id: "legend", Name: "Legend", StartSkill: skill.Id, Probability: .1,
            Conditions: [], Buffs: [], PowerExtra: 1, RequiredLevel: 1, Animation: "fx");
        var rules = new BattleRuleSet().Then("test", input =>
            input.Kind == BattleRuleValue.LegendChance && input.ContentId == candidate.Id &&
            input.SkillName == skill.Name && input.Source?.BuffLevel("focus") > 0 ? .85 : input.Value);
        _ = new BattleState(new BattleGrid(4, 4), [hero], rules: rules);
        var resolver = new LegendSkillResolver();
        var random = new FixedRandomService(.8);
        Assert.Same(skill, resolver.Resolve([candidate], skill, random, hero));
        hero.TryApplyBuff(new BattleBuffInstance(new() { Id = "focus", Name = "focus", IsDebuff = false }, 1, 3, hero.Id, 0));
        Assert.IsType<LegendSkillInstance>(resolver.Resolve([candidate], skill, random, hero));
        Assert.Same(skill, resolver.Resolve([candidate], skill, new FixedRandomService(.9), hero));
        Assert.Same(skill, resolver.Resolve([candidate with { RequiredLevel = 2 }], skill, random, hero));
        Assert.Same(skill, resolver.Resolve([candidate], skill, random));
    }

    [Fact]
    public void RageLimitFollowsCharacterConfigurationThroughCarryover()
    {
        var config = new GameConfig { BattleRageLimit = 80 };
        var definition = CreateUnit("hero", 1, new(0, 0)).Character.Definition;
        var hero = Game.Core.Model.Character.CharacterMapper.CreateInitial("hero", definition, new(), config);
        var unit = new BattleUnit("hero", hero, 1, new(0, 0), rage: 45);
        unit.AddRage(int.MaxValue);
        Assert.Equal(80, unit.Rage);
        unit.SpendRage(30);
        hero.ApplyBattleCarryover(unit.Hp, unit.Mp, unit.Rage);
        Assert.Equal(50, hero.CurrentRage);
        Assert.Throws<ArgumentOutOfRangeException>(() => new GameConfig { BattleRageLimit = 0 });
    }

    [Fact]
    public void CastRulesReadTheResolvedSkillAndCurrentBuffLevel()
    {
        var hero = CreateUnit("hero", 1, new(0, 0));
        hero.Character.SetExternalSkillState(TestContentFactory.CreateExternalSkill("strike", castSize: 1), 1, 0, true);
        var skill = hero.Character.ExternalSkills.Single();
        var rules = new BattleRuleSet().Then("range", x =>
            x.Kind == BattleRuleValue.CastRange && x.SkillName == skill.Name && x.WeaponType == skill.WeaponType
                ? x.Value + x.Source!.Value.BuffLevel("reach") : x.Value);
        _ = new BattleState(new BattleGrid(5, 5), [hero], rules: rules);
        Assert.Equal(1, BattleSkillTargeting.ResolveEffectiveCastSize(hero, skill));
        hero.TryApplyBuff(new BattleBuffInstance(new() { Id = "reach", Name = "reach", IsDebuff = false }, 2, 1, hero.Id, 0));
        Assert.Equal(3, BattleSkillTargeting.ResolveEffectiveCastSize(hero, skill));
    }

    [Fact]
    public void DamageRulesDistinguishSkillKindAndConfiguredPlayerTeamFromCasterAllies()
    {
        var caster = CreateUnit("caster", 1, new(0, 0));
        var enemy = CreateUnit("enemy", 2, new(1, 0));
        var other = CreateUnit("other", 2, new(2, 0));
        caster.Character.SetExternalSkillState(TestContentFactory.CreateExternalSkill("strike"), 1, 0, true);
        var rules = new BattleRuleSet().Then("test", x => x.SkillKind == SkillKind.External
            ? x.Value + x.LivingPlayerCount * 10 + x.LivingAllyCount : x.Value);
        var state = new BattleState(new BattleGrid(4, 4), [caster, enemy, other],
            new BattleRuleSettings { PlayerTeam = 2 }, rules);
        double Resolve() => state.Rules.Resolve(BattleRuleValue.SkillDamage, 100, 1000, caster, enemy,
            skill: caster.Character.ExternalSkills.Single());
        Assert.Equal(120, Resolve());
        other.TakeDamage(other.Hp);
        Assert.Equal(110, Resolve());
    }

    [Fact]
    public void LineCastsKeepDifferentAimCellsEvenWhenCoverageMatches()
    {
        BattleActionResult Cast(int x)
        {
            var hero = CreateUnit("hero", 1, new(2, 2));
            var enemy = CreateUnit("enemy", 2, new(4, 2));
            hero.Character.SetExternalSkillState(TestContentFactory.CreateExternalSkill("line", powerBase: 10,
                castSize: 4, impactType: Game.Core.Definitions.Skills.SkillImpactType.Line, impactSize: 3),
                level: 1, exp: 0, active: true);
            var state = new BattleState(new BattleGrid(7, 5), [hero, enemy]);
            var engine = new BattleEngine();
            hero.ActionGauge = 100;
            engine.BeginAction(state, hero.Id);
            var result = engine.CastSkill(state, hero.Id, hero.Character.GetExternalSkills().Single(), new(x, 2));
            Assert.True(result.Success);
            Assert.Same(result.Value!.SkillCast, result.Messages.OfType<BattleFact>().Single(f => f.Kind == BattleFactKind.SkillCast).SkillCast);
            Assert.Equal(new GridPosition(2, 2), result.Value.SkillCast!.SourcePosition);
            Assert.Equal(new GridPosition(x, 2), result.Value.SkillCast.TargetPosition);
            return result.Value;
        }
        Assert.Equal(Cast(3).ImpactedPositions, Cast(4).ImpactedPositions);
    }

    [Fact]
    public void RulesAreOrderedGuardedAndSharedByPreviewAndExecution()
    {
        var hero = CreateUnit("hero", 1, new(0, 0));
        var enemy = CreateUnit("enemy", 2, new(3, 0), maxHp: 500);
        hero.Character.SetExternalSkillState(TestContentFactory.CreateExternalSkill("strike", powerBase: 10, castSize: 1),
            level: 1, exp: 0, active: true);
        var skill = hero.Character.GetExternalSkills().Single();
        var warnings = new List<string>();
        var rules = new BattleRuleSet().Then("first", x => x.Kind switch
        {
            BattleRuleValue.SkillDamage when x.SkillName == skill.Name && x.WeaponType == skill.WeaponType
                && x.CriticalDamageShare == 1 && x.LivingAllyCount == 0 => 17,
            BattleRuleValue.ActionSpeed => 4,
            BattleRuleValue.Movement => 6,
            BattleRuleValue.CastRange => 3,
            BattleRuleValue.MpCost => 3,
            BattleRuleValue.CriticalChance when x.SkillName == skill.Name => 1,
            BattleRuleValue.VictorySilver => 111,
            _ => x.Value
        }, _ => new(BattleOutcomeKind.Winner, 1))
        .Then("double", x => x.Kind == BattleRuleValue.SkillDamage ? 2 * x.Value : x.Value)
        .Then("bad", x => x.Kind switch
        {
            BattleRuleValue.SkillDamage => double.NaN,
            BattleRuleValue.MpCost => -1,
            BattleRuleValue.Movement => throw new InvalidOperationException(),
            BattleRuleValue.CastRange => int.MaxValue,
            _ => x.Value
        }, _ => new(BattleOutcomeKind.Winner, 999));
        var state = new BattleState(new BattleGrid(5, 5), [hero, enemy], rules: rules, warn: warnings.Add);
        Assert.Equal(6, hero.MovePower);
        Assert.Equal(4, hero.ActionSpeed);
        Assert.Equal(3, BattleSkillTargeting.ResolveEffectiveCastSize(hero, skill));
        var calculator = new BattleDamageCalculator();
        Assert.Equal(34, new BattleDamageEstimator(calculator).Estimate(hero, enemy, skill).Damage);
        Assert.True(calculator.CalculateSkillDamage(new BattleDamageContext(hero, enemy, skill)).IsCritical);
        var engine = new BattleEngine(calculator);
        hero.ActionGauge = 100;
        engine.BeginAction(state, hero.Id);
        Assert.Equal(3, engine.EvaluateSkillAvailability(state, hero.Id, skill).MpCost);
        var mp = hero.Mp;
        var result = engine.CastSkill(state, hero.Id, skill, enemy.Position);
        Assert.True(result.Success);
        Assert.Equal(mp - 3, hero.Mp);
        Assert.Equal(466, enemy.Hp);
        Assert.Equal(1, BattleOutcomeEvaluator.Evaluate(state).WinningTeam);
        Assert.Equal(111, OrdinaryBattleVictorySettlementCalculator.Calculate(state, 0).Silver);
        Assert.Contains(warnings, x => x.Contains("bad rule SkillDamage"));
    }
}
