namespace Game.Core.Battle;

public sealed record BattleTurnCandidate(
    BattleTurnPlan Plan,
    int DistanceToNearestEnemy,
    int MoveCost,
    BattleSkillAiEvaluation Evaluation,
    double Preference = 1,
    int MpCost = 0,
    int RageCost = 0,
    IReadOnlyList<BattleUnit>? Targets = null,
    bool IsSupport = false)
{
    public double Attraction { get; init; }
}
