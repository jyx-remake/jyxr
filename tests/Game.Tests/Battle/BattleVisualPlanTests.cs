using Game.Core.Affix;
using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Definitions.Skills;
using Game.Core.Model;
using Game.Core.Model.Skills;
using Game.Presentation.Battle;

namespace Game.Tests;

public sealed class BattleVisualPlanTests
{
    private static readonly GridPosition Origin = new(1, 1);
    private static readonly GridPosition Aim = new(2, 1);
    private static readonly GridPosition Other = new(2, 2);
    private static readonly BattleActionResult Action = new(["a", "b", "a"], [Aim, Other, new(3, 1)]);
    private static readonly Dictionary<string, GridPosition> Positions = new() { ["a"] = Aim, ["b"] = Other };
    private static readonly BattlePresentationDefinition Style = new(
        new(6, 0.4f), new(14, 0.9f, 0.24), new(6, 18), BattleImpactMode.Targets);

    private static BattleVisualPlan Plan(BattlePresentationDefinition? style, GridPosition? aim = null) =>
        BattleVisualPlan.Create("hero", Origin, aim ?? Aim, Action, Positions, style, true);

    private static BattleFact Damage(bool critical = false, string target = "a", string source = "hero", int amount = 10) =>
        new(BattleFactKind.Damaged, target, damage: new BattleDamageEvent(amount, critical, source));

    [Fact]
    public void Afterimage_OnlyActiveProvidersContributeAndHighestPriorityWins()
    {
        var owner = TestContentFactory.CreateCharacterInstance("hero", TestContentFactory.CreateCharacterDefinition("hero"));
        Assert.Null(owner.Projection.MoveAfterimage);
        owner.LearnTalent(new TalentDefinition { Id = "custom", Name = "自创", Affixes = [new MoveAfterimageAffix("淡红")] });
        Assert.Equal("淡红", owner.Projection.MoveAfterimage!.Color);
        var equipment = TestContentFactory.CreateEquipment("gear") with { Affixes = [new MoveAfterimageAffix("紫", Priority: 5)] };
        owner.AddEquipmentInstance(new EquipmentInstance("gear1", equipment));
        owner.RebuildSnapshot();
        Assert.Equal("紫", owner.Projection.MoveAfterimage!.Color);
        var skill = TestContentFactory.CreateInternalSkill("step", affixes: [new(new MoveAfterimageAffix("青绿", Priority: 8), 5, true)]);
        owner.SetInternalSkillState(skill, 4, 0);
        owner.EquipInternalSkill("step");
        Assert.Equal("紫", owner.Projection.MoveAfterimage!.Color);
        owner.SetInternalSkillState(skill, 5, 0);
        Assert.Equal("青绿", owner.Projection.MoveAfterimage!.Color);
        owner.EquipInternalSkill(null);
        Assert.Equal("紫", owner.Projection.MoveAfterimage!.Color);
        owner.RemoveEquipment(equipment.SlotType);
        owner.RebuildSnapshot();
        Assert.Equal("淡红", owner.Projection.MoveAfterimage!.Color);
        owner.RemoveTalent("custom");
        Assert.Null(owner.Projection.MoveAfterimage);
    }

    [Fact]
    public void Afterimage_UsesLaterTiesAndExcludesReplacedTalents()
    {
        var owner = TestContentFactory.CreateCharacterInstance("hero", TestContentFactory.CreateCharacterDefinition("hero"));
        var skill = TestContentFactory.CreateExternalSkill("jump", affixes: [new(new MoveAfterimageAffix("金"), 2)]);
        owner.SetExternalSkillState(skill, 1, 0, true);
        Assert.Null(owner.Projection.MoveAfterimage);
        owner.SetExternalSkillState(skill, 2, 0, true);
        Assert.Equal("金", owner.Projection.MoveAfterimage!.Color);
        owner.LearnTalent(new TalentDefinition { Id = "old", Name = "old", Affixes = [new MoveAfterimageAffix("蓝")] });
        Assert.Equal("蓝", owner.Projection.MoveAfterimage!.Color);
        owner.LearnTalent(new TalentDefinition { Id = "new", Name = "new", ReplaceTalentIds = ["old"] });
        Assert.Equal("金", owner.Projection.MoveAfterimage!.Color);
    }

    [Fact]
    public void ImpactModes_ReuseTheSameActionWithoutChangingItsAreaOrTargets()
    {
        Assert.Same(Action.ImpactedPositions, Plan(null).Impacts);
        Assert.Same(Action.ImpactedPositions, Plan(Style with { ImpactMode = BattleImpactMode.Cells }).Impacts);
        Assert.Equal([Aim, Other], Plan(Style).Impacts);
        Assert.Equal([Origin], Plan(Style with { ImpactMode = BattleImpactMode.Caster }).Impacts);
        Assert.Equal([Aim], Plan(Style with { ImpactMode = BattleImpactMode.Center }).Impacts);
        Assert.Empty(BattleVisualPlan.Create("hero", Origin, Aim, Action with { AffectedUnitIds = [] },
            Positions, Style, true).Impacts);
        Assert.Equal([Aim, Other, new(3, 1)], Action.ImpactedPositions);
        Assert.Equal(["a", "b", "a"], Action.AffectedUnitIds);
    }

    [Fact]
    public void HitMotion_UsesOnlyPositiveDamageByCasterAndFallsBackForCriticalHits()
    {
        var plan = Plan(Style);
        Assert.Equal(Style.Hit, plan.HitFor(Damage()));
        Assert.Equal(Style.CriticalHit, plan.HitFor(Damage(true)));
        Assert.Equal(Style.Hit, Plan(Style with { CriticalHit = null }).HitFor(Damage(true)));
        Assert.Null(plan.HitFor(Damage(target: "hero")));
        Assert.Null(plan.HitFor(Damage(source: "b")));
        Assert.Null(plan.HitFor(Damage(amount: 0)));
        Assert.Null(plan.HitFor(new(BattleFactKind.Healed, "a")));
        Assert.Null(Plan(null).HitFor(Damage()));
    }

    [Fact]
    public void AttackMotion_ScalesWithDistanceAndSkipsSelf()
    {
        Assert.Null(Plan(Style, Origin).Attack);
        Assert.Equal(Style.Attack, Plan(Style).Attack);
        Assert.Equal(new AttackMotion(3, 9), Plan(Style, Other).Attack);
    }

    [Fact]
    public void Cast_CapturesLevelFormAndLegendBeforeGrowthAndHonorsPlayerSetting()
    {
        var owner = TestContentFactory.CreateCharacterInstance("hero", TestContentFactory.CreateCharacterDefinition("hero"));
        var skill = TestContentFactory.CreateExternalSkill("s",
            levelOverrides: [new ExternalSkillLevelDefinition(2) { BattlePresentation = new(Attack: new(2, 12)) }],
            formSkills: [new FormSkillDefinition("s.f", "form", "", null, 1, 0, SkillCostDefinition.None,
                null, 0, "", "", []) { BattlePresentation = new(Hit: new(Flash: 0.5f)) }])
            with { BattlePresentation = new(new(3), Attack: new(1, 6), ImpactMode: BattleImpactMode.Center) };
        skill.Resolve(TestContentFactory.CreateRepository());
        var instance = new ExternalSkillInstance(skill, owner, true) { Level = 2 };
        var form = instance.GetFormSkills().Single();
        var legend = new LegendSkillInstance(new LegendSkillDefinition("l", "l", "s.f", 1, [], [])
            { BattlePresentation = new(ImpactMode: BattleImpactMode.Caster) }, form);
        var action = Action with { SkillCast = BattleSkillCastInfo.Create(form, legend) };
        instance.Level = 3;
        Assert.Equal(new AttackMotion(1, 6), instance.BattlePresentation.Attack);
        Assert.Equal(BattleImpactMode.Center, form.BattlePresentation.ImpactMode);
        var plan = BattleVisualPlan.Create("hero", Origin, Aim, action, Positions, Style, true);
        Assert.Equal(new AttackMotion(2, 12), plan.Attack);
        Assert.Equal(new HitMotion(Flash: 0.5f), plan.HitFor(Damage()));
        Assert.Equal(Style.CriticalHit, plan.HitFor(Damage(true)));
        Assert.Equal([Origin], plan.Impacts);
        var disabled = BattleVisualPlan.Create("hero", Origin, Aim, action, Positions, Style, false);
        Assert.Same(Action.ImpactedPositions, disabled.Impacts);
        Assert.Null(disabled.Attack);
        Assert.Null(disabled.HitFor(Damage(true)));
    }
}
