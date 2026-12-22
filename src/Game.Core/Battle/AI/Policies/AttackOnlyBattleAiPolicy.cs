using Game.Core.Definitions.Skills;
using Game.Core.Model.Skills;

namespace Game.Core.Battle;

internal sealed class AttackOnlyBattleAiPolicy : IBattleAiPolicy
{
    public IReadOnlyList<BattleTurnCandidate> GenerateCandidates(
        BattleState state,
        BattleUnit unit,
        BattleTurnCandidateGenerator generator)
    {
        ArgumentNullException.ThrowIfNull(generator);

        var attackCandidates = generator.Generate(
            state,
            unit.Id,
            new BattleTurnCandidateGenerationOptions(
                AllowSkillCandidates: true,
                AllowRestCandidates: false,
                AllowMovement: true,
                SkillFilter: skill => skill is not SpecialSkillInstance
                    { Definition.Intent: SpecialSkillIntent.Support }));
        if (attackCandidates.Count > 0)
        {
            var damaging = attackCandidates.Where(c => c.Evaluation.EnemyDamage > 0).ToArray();
            return damaging.Length > 0 ? damaging : attackCandidates;
        }

        return generator.Generate(
            state,
            unit.Id,
            new BattleTurnCandidateGenerationOptions(
                AllowSkillCandidates: false,
                AllowRestCandidates: true,
                AllowMovement: true));
    }
}
