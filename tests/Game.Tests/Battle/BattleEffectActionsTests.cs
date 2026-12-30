using Game.Core.Affix;
using Game.Core.Battle;
using Game.Core.Model;

namespace Game.Tests;

public sealed partial class BattleEngineTests
{
    [Fact]
    public void AbilityActionsCheckPolicyAndExpireWithInvocation()
    {
        var hero = CreateUnit("hero", 1, new(1,1));
        hero.Character.SetExternalSkillState(TestContentFactory.CreateExternalSkill("test"), 1, 0, true);
        var state = new BattleState(new BattleGrid(5,5), [hero])
        {
            ActionPolicy = request => request.Operation != BattleOperation.Position
        };
        var engine = new BattleEngine();
        using var command = state.BeginCommand();
        BattleAbilityEffectContext ability;
        using (state.EnterEffect("test"))
        {
            ability = new BattleAbilityEffectContext(engine, state, hero, [], new(2,3),
                hero.Character.ExternalSkills.Single(), engine.RandomService);
            Assert.Throws<InvalidOperationException>(() => ability.TryRelocate(hero, new(2,2)));
            Assert.Equal(new GridPosition(1,1), hero.Position);
        }
        using (state.EnterEffect("other"))
            Assert.Throws<InvalidOperationException>(() => ability.ApplyDirectDamage(hero, 5));
    }

    [Fact]
    public void BoardHolesCannotBeAimedAtOrIncludedInAreaEffects()
    {
        var hole = new GridPosition(2, 1);
        var grid = new BattleGrid(5, 5, [hole]);
        var hero = CreateUnit("hero", 1, new(1, 1));
        var enemy = CreateUnit("enemy", 2, new(3, 1));
        var strike = TestContentFactory.CreateExternalSkill("strike", powerBase: 10, castSize: 3,
            impactType: Game.Core.Definitions.Skills.SkillImpactType.Square, impactSize: 1);
        hero.Character.SetExternalSkillState(strike, 1, 0, true);
        var skill = hero.Character.GetExternalSkills().Single();
        var state = new BattleState(grid, [hero, enemy]);
        var engine = new BattleEngine();
        hero.ActionGauge = 100;
        engine.BeginAction(state, hero.Id);
        Assert.DoesNotContain(hole, BattleSkillTargeting.EnumerateCastTargets(hero.Position, 3, false, grid));
        Assert.False(engine.CastSkill(state, hero.Id, skill, hole).Success);
        var result = engine.CastSkill(state, hero.Id, skill, enemy.Position);
        Assert.True(result.Success);
        Assert.DoesNotContain(hole, result.Value!.ImpactedPositions);
        Assert.Contains(enemy.Position, result.Value.ImpactedPositions);
    }

    [Fact]
    public void AbilitySummonsUseCastCellAndIndependentScopedTemplates()
    {
        var hero = CreateUnit("hero", 1, new(1, 1));
        var strike = TestContentFactory.CreateExternalSkill("strike");
        hero.Character.SetExternalSkillState(strike, 1, 0, true);
        var repo = TestContentFactory.CreateRepository(characters: [hero.Character.Definition], externalSkills: [strike]);
        var state = new BattleState(new BattleGrid(5, 5, [new(0, 0)]), [hero])
        {
            EffectServices = new(repo, new GameConfig(), _ => false)
        };
        var engine = new BattleEngine();
        using var command = state.BeginCommand();
        BattleSummons summons;
        using (state.EnterEffect("test"))
        {
            var context = new BattleAbilityEffectContext(engine, state, hero, [], new(2, 3),
                hero.Character.ExternalSkills.Single(), engine.RandomService);
            summons = context.Summons;
            var id = hero.Character.Definition.Id;
            Assert.Null(summons.Create(id, hero.Position));
            Assert.Null(summons.Create(id, new(0, 0)));
            var copy = Assert.IsType<BattleUnit>(summons.Create(id, context.Aim,
                record => record with { Id = hero.Id, DefinitionId = "other", Name = "helper" }));
            Assert.Equal(new GridPosition(2, 3), copy.Position);
            Assert.Equal(hero.Team, copy.Team);
            Assert.Equal(id, copy.Character.Definition.Id);
            Assert.NotEqual(hero.Id, copy.Character.Id);
            Assert.Equal("helper", copy.Character.Name);
            Assert.NotEqual("helper", hero.Character.Name);
            Assert.Equal(2, summons.LivingUnits.Count);
        }
        Assert.Throws<InvalidOperationException>(() => summons.Create(hero.Character.Definition.Id, new(2, 4)));
    }

    [Fact]
    public void EffectActionsRequireLiveExecutionAndKeepSummonStateIndependent()
    {
        var hero = CreateUnit("hero", 1, new(1, 1), hp: 44, mp: 15, rage: 2);
        var enemy = CreateUnit("enemy", 2, new(2, 1));
        var strike = TestContentFactory.CreateExternalSkill("strike", powerBase: 10);
        hero.Character.SetExternalSkillState(strike, 1, 0, true);
        var sword = TestContentFactory.CreateEquipment("sword");
        var original = new EquipmentInstance("weapon-1", sword,
            [new StatModifierAffix(StatType.Bili, ModifierValue.Add(17))]);
        hero.Character.AddEquipmentInstance(original);
        var repo = TestContentFactory.CreateRepository(characters: [hero.Character.Definition], externalSkills: [strike],
            equipment: [sword]);
        int wallet = 0;
        var state = new BattleState(new BattleGrid(5, 5, [new(0, 0)]), [hero, enemy])
        {
            EffectServices = new(repo, new GameConfig(), amount => (wallet += amount) > 0)
        };
        var engine = new BattleEngine();
        using var command = state.BeginCommand();
        BattleEffectActions actions;
        using (state.EnterEffect("test"))
        {
            BattleHookContext Context(BattleHookExecutionMode mode) =>
                new(engine, state, HookTiming.AfterSkillCast, hero, engine.RandomService, mode);
            Assert.Throws<InvalidOperationException>(() => Context(BattleHookExecutionMode.Preview).Actions);
            actions = Context(BattleHookExecutionMode.Execute).Actions;
            Assert.False(actions.Move(hero, enemy.Position));
            Assert.False(actions.Move(hero, new(-1, 1)));
            Assert.False(actions.CastAt(hero, hero.Character.GetExternalSkills().Single(), new(0, 0)));
            Assert.Null(actions.Clone(hero, new(0, 0)));
            Assert.True(actions.Swap(hero, enemy));
            Assert.Equal(new GridPosition(2, 1), hero.Position);
            Assert.True(actions.Move(hero, new(2, 2)));
            actions.Write(hero, "count", 7);
            Assert.True(actions.SetCooldown(hero, strike.Id, 5));
            Assert.Null(actions.Clone(hero, enemy.Position));
            var clone = Assert.IsType<BattleUnit>(actions.Clone(hero, new(3, 2)));
            Assert.Equal((44, 15, 2), (clone.Hp, clone.Mp, clone.Rage));
            Assert.NotSame(hero.Character, clone.Character);
            Assert.NotSame(original, clone.Character.GetEquipment(EquipmentSlotType.Weapon));
            Assert.Equal(hero.Character.GetBaseStat(StatType.Bili) + 17, clone.GetStat(StatType.Bili));
            Assert.Equal(0, actions.Read(clone, "count"));
            Assert.Equal(7, actions.Read(hero, "count"));
            actions.SetCooldown(hero, strike.Id, 0);
            Assert.Equal(5, clone.Character.GetExternalSkills().Single().CurrentCooldown);
            Assert.Equal(43, actions.DrainHp(clone, 1000));
            Assert.Equal(1, clone.Hp);
            Assert.Equal(44, hero.Hp);
            Assert.True(actions.CastAt(hero, hero.Character.GetExternalSkills().Single(), enemy.Position));
            Assert.NotNull(actions.Summon(hero.Character.Definition.Id, new(4, 2)));
            Assert.True(actions.GrantSilver(25));
        }
        Assert.Throws<InvalidOperationException>(() => actions.GrantSilver(5));
        Assert.Equal(25, wallet);
    }

    [Fact]
    public void RevivalRequiresPendingDefeatAndConsumesOneUse()
    {
        var hero = CreateUnit("hero", 1, new(1, 1), hp: 0);
        var state = new BattleState(new BattleGrid(5, 5), [hero]);
        var engine = new BattleEngine();
        using var command = state.BeginCommand();
        using var scope = state.EnterEffect("test");
        var hook = new BattleHookContext(engine, state, HookTiming.BeforeDefeated, hero,
            engine.RandomService, BattleHookExecutionMode.Execute);
        hook.Revive("second", 40, 10);
        Assert.True(hook.IsDefeatPrevented);
        Assert.Equal((40, 10), (hero.Hp, hero.Mp));
        Assert.Equal(1, hero.GetAbilityUsageCount("second"));
        Assert.Throws<InvalidOperationException>(() => hook.Revive("second", 60));
    }
}
