using Game.Core.Affix;
using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Model;

namespace Game.Tests;

public sealed class BattleEffectProjectionTests
{
    [Fact]
    public void Projection_ReusesStableInputsAndTracksCharacterAndBuffChanges()
    {
        var unit = CreateUnit("hero", 0);
        var state = new BattleState(new BattleGrid(2, 1), [unit]);
        var resolver = state.ProjectionResolver;
        var initial = resolver.GetEffectiveProjection(unit);
        Assert.Same(initial, resolver.GetEffectiveProjection(unit));

        var talent = new TalentDefinition
        {
            Id = "sight", Name = "sight", Affixes = [new TraitAffix(TraitId.MindEye)],
        };
        unit.Character.LearnTalent(talent);
        Assert.True(unit.HasTrait(TraitId.MindEye));

        var buff = new BuffDefinition
        {
            Id = "root", Name = "root", IsDebuff = true, Affixes = [new TraitAffix(TraitId.CannotMove)],
        };
        unit.TryApplyBuff(new BattleBuffInstance(buff, 1, 1, unit.Id, 0));
        Assert.True(unit.HasTrait(TraitId.CannotMove));
        unit.Character.RemoveTalent(talent.Id);
        Assert.False(unit.HasTrait(TraitId.MindEye));
        Assert.True(unit.HasTrait(TraitId.CannotMove));
        unit.RemoveBuffs(_ => true);
        Assert.False(unit.HasTrait(TraitId.CannotMove));
    }

    [Fact]
    public void Projection_TracksProviderChangesEvenWhenAuraCountStaysTheSame()
    {
        var left = CreateUnit("left", 0);
        var right = CreateUnit("right", 4);
        var unit = CreateUnit("hero", 1);
        var state = new BattleState(new BattleGrid(5, 1), [left, right, unit]);
        var aura = new ScopedBattleEffectDefinition
        {
            Id = "guard",
            Scope = new NearbyAlliesBattleUnitSelectorDefinition(1, IncludeSelf: false),
            Activation = BattleEffectActivation.SourceAlive,
            Affixes = [new HookAffix { Timing = HookTiming.BeforeMove }],
        };
        using (state.BeginCommand())
        {
            state.ScopedEffects.Grant(state, left, aura, null);
            state.ScopedEffects.Grant(state, right, aura, null);
        }
        AffixProjection Read() => state.ProjectionResolver.GetEffectiveProjection(unit);
        var first = Read();
        Assert.Same(left, Assert.Single(first.HooksByTiming[HookTiming.BeforeMove]).Provider);
        Assert.Same(first, Read());
        unit.Position = new GridPosition(3, 0);
        Assert.Same(right, Assert.Single(Read().HooksByTiming[HookTiming.BeforeMove]).Provider);
        right.TakeDamage(right.Hp);
        Assert.Empty(Read().HooksByTiming);
        left.Position = new GridPosition(2, 0);
        Assert.Same(left, Assert.Single(Read().HooksByTiming[HookTiming.BeforeMove]).Provider);
    }

    private static BattleUnit CreateUnit(string id, int x) =>
        new(id, TestContentFactory.CreateCharacterInstance(id, TestContentFactory.CreateCharacterDefinition(id)),
            1, new GridPosition(x, 0));
}
