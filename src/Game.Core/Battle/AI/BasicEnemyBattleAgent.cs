using Game.Core.Model;

namespace Game.Core.Battle;

public readonly record struct BattleAiOption(BattleTurnCandidate Candidate, BattleAiScore Score);

public sealed class BasicEnemyBattleAgent : IBattleAgent
{
    private readonly BattleTurnCandidateGenerator _candidateGenerator;
    private readonly IBattleAiPolicyResolver _policyResolver;

    public BasicEnemyBattleAgent(
        BattleTurnCandidateGenerator candidateGenerator,
        IBattleAiPolicyResolver policyResolver)
    {
        _candidateGenerator = candidateGenerator ?? throw new ArgumentNullException(nameof(candidateGenerator));
        _policyResolver = policyResolver ?? throw new ArgumentNullException(nameof(policyResolver));
    }

    public BattleTurnPlan Decide(BattleState state, string unitId) =>
        Choose(state, unitId, null);

    public IReadOnlyList<BattleAiOption> Explain(BattleState state, string unitId)
    {
        var options = new List<BattleAiOption>();
        Choose(state, unitId, options);
        return options;
    }

    private BattleTurnPlan Choose(BattleState state, string unitId, List<BattleAiOption>? trace)
    {
        ArgumentNullException.ThrowIfNull(state);
        var unit = state.GetUnit(unitId);
        var candidates = _policyResolver.Resolve(unit.AiType).GenerateCandidates(state, unit, _candidateGenerator);
        var scoring = new BattleAiScoring(_candidateGenerator.Engine, state, unit,
            candidates.Any(c => !c.IsSupport && c.Plan.MainAction.Kind == BattleMainActionKind.CastSkill));
        BattleAiOption? best = null;
        foreach (var candidate in candidates)
        {
            var option = new BattleAiOption(candidate, scoring.Score(candidate));
            trace?.Add(option);
            if (best is null || Compare(option, best.Value, scoring.Retreat) < 0)
                best = option;
        }
        trace?.Sort((a, b) => Compare(a, b, scoring.Retreat));
        return best?.Candidate.Plan ?? new BattleTurnPlan(unitId, unit.Position, BattleMainActionPlan.Rest());
    }

    private static int Compare(BattleAiOption a, BattleAiOption b, bool retreat)
    {
        var left = a.Candidate;
        var right = b.Candidate;
        var order = b.Score.Total.CompareTo(a.Score.Total);
        if (order != 0) return order;
        order = right.Evaluation.EnemyKills.CompareTo(left.Evaluation.EnemyKills);
        if (order != 0) return order;
        order = right.Evaluation.EnemyDamage.CompareTo(left.Evaluation.EnemyDamage);
        if (order != 0) return order;
        order = left.Evaluation.AllyDamage.CompareTo(right.Evaluation.AllyDamage);
        if (order != 0) return order;
        var la = left.Plan.MainAction;
        var ra = right.Plan.MainAction;
        order = la.Kind.CompareTo(ra.Kind);
        if (order != 0) return order;
        order = left.IsSupport.CompareTo(right.IsSupport);
        if (order != 0) return order;
        order = left.DistanceToNearestEnemy.CompareTo(right.DistanceToNearestEnemy);
        if (order != 0) return retreat || (la.Kind == BattleMainActionKind.CastSkill && !left.IsSupport)
            ? -order : order;
        order = left.MoveCost.CompareTo(right.MoveCost);
        if (order != 0) return order;
        order = CompareCells(left.Plan.MoveDestination, right.Plan.MoveDestination);
        if (order != 0) return order;
        order = CompareCells(la.TargetPosition ?? default, ra.TargetPosition ?? default);
        return order != 0 ? order : string.CompareOrdinal(la.SkillId, ra.SkillId);
    }

    private static int CompareCells(GridPosition a, GridPosition b) =>
        a.Y == b.Y ? a.X.CompareTo(b.X) : a.Y.CompareTo(b.Y);
}
