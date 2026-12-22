using Game.Core.Model;
using Game.Core.Model.Skills;
using Game.Core.Definitions.Skills;

namespace Game.Core.Battle;

public sealed class BattleTurnCandidateGenerator
{
    private readonly BattleEngine _engine;
    internal BattleEngine Engine => _engine;
    private readonly IReadOnlyList<IBattleSkillAiScorer> _skillScorers;

    public BattleTurnCandidateGenerator(
        BattleEngine engine,
        IReadOnlyList<IBattleSkillAiScorer>? skillScorers = null)
    {
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _skillScorers = skillScorers ?? [new DamageSkillAiScorer(), new SpecialSkillAiScorer()];
    }

    public IReadOnlyList<BattleTurnCandidate> Generate(
        BattleState state,
        string unitId,
        BattleTurnCandidateGenerationOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentException.ThrowIfNullOrWhiteSpace(unitId);

        options ??= BattleTurnCandidateGenerationOptions.Default;
        var unit = state.GetUnit(unitId);
        IReadOnlyDictionary<GridPosition, int> reachablePositions = options.AllowMovement
            ? _engine.GetReachablePositions(state, unitId)
            : new Dictionary<GridPosition, int> { [unit.Position] = 0 };
        var preparedSkills = options.AllowSkillCandidates
            ? PrepareSkills(state, unit, options.SkillFilter)
            : [];
        var enemyPositions = state.Units
            .Where(other => other.IsAlive && state.AreEnemies(unit, other))
            .Select(static other => other.Position)
            .ToArray();
        var protection = new BattleProtection(state);
        var candidates = new List<BattleTurnCandidate>();

        foreach (var (destination, moveCost) in reachablePositions)
        {
            var distanceToNearestEnemy = GetDistanceToNearestEnemy(enemyPositions, destination);
            if (options.AllowSkillCandidates)
            {
                foreach (var preparedSkill in preparedSkills)
                {
                    var skill = preparedSkill.Skill;
                    var cells = BattleSkillTargeting.EnumerateCastTargets(
                                 destination,
                                 preparedSkill.CastSize,
                                 skill.CanCastAtSelf,
                                 state.Grid);
                    foreach (var target in protection.Allowed(unit, skill, destination, cells, preparedSkill.ImpactSize))
                    {
                        var impact = BattleEngine.GetImpactPositions(
                            destination, target, skill.ImpactType, preparedSkill.ImpactSize);
                        var targets = BattleSkillTargeting.ResolveEffectiveTargets(state, unit, skill, impact, destination);
                        if (skill is not SpecialSkillInstance && !targets.Any(t => state.AreEnemies(unit, t)))
                            continue;

                        var context = new BattleSkillAiContext(state, unit, skill, destination, target, targets)
                            { Protection = protection };
                        var evaluation = preparedSkill.Scorer.Score(context).WithBuffs(context);
                        var support = skill is SpecialSkillInstance { Definition.Intent: SpecialSkillIntent.Support };
                        if (support ? evaluation.Support <= 0 :
                            evaluation.EnemyDamage <= 0 && evaluation.Control <= 0)
                            continue;

                        candidates.Add(new BattleTurnCandidate(
                            new BattleTurnPlan(unit.Id, destination, BattleMainActionPlan.CastSkill(skill.Id, target)),
                            distanceToNearestEnemy, moveCost, evaluation, preparedSkill.Preference,
                            preparedSkill.MpCost, skill.RageCost, targets, support)
                        {
                            Attraction = support ? 0 : protection.Attraction(unit, skill, destination, targets)
                        });
                    }
                }
            }

            if (options.AllowRestCandidates)
                candidates.Add(new BattleTurnCandidate(
                    new BattleTurnPlan(unit.Id, destination, BattleMainActionPlan.Rest()),
                    distanceToNearestEnemy, moveCost, BattleSkillAiEvaluation.Empty));
        }
        return candidates;
    }

    private IReadOnlyList<PreparedSkill> PrepareSkills(
        BattleState state,
        BattleUnit unit,
        Func<SkillInstance, bool>? skillFilter)
    {
        var preparedSkills = new List<PreparedSkill>();
        foreach (var skill in BattleSkillCatalog.CollectSelectableSkills(unit))
        {
            if (skillFilter is not null && !skillFilter(skill))
            {
                continue;
            }

            if (unit.EffectiveStyle.Support == 0 &&
                skill is SpecialSkillInstance { Definition.Intent: SpecialSkillIntent.Support }) continue;

            var availability = _engine.EvaluateSkillAvailability(state, unit.Id, skill);
            if (!availability.IsAvailable)
            {
                continue;
            }

            var scorer = _skillScorers.FirstOrDefault(candidateScorer => candidateScorer.CanScore(skill));
            if (scorer is null)
            {
                continue;
            }

            preparedSkills.Add(new PreparedSkill(
                skill,
                scorer, availability.MpCost, unit.EffectiveStyle.Preference(skill),
                BattleSkillTargeting.ResolveEffectiveCastSize(unit, skill),
                BattleSkillTargeting.ResolveEffectiveImpactSize(unit, skill)));
        }

        return preparedSkills;
    }

    private static int GetDistanceToNearestEnemy(
        IReadOnlyList<GridPosition> enemyPositions,
        GridPosition destination) =>
        enemyPositions.Count == 0
            ? 0
            : enemyPositions.Min(destination.ManhattanDistanceTo);

    private sealed record PreparedSkill(
        SkillInstance Skill,
        IBattleSkillAiScorer Scorer,
        int MpCost, double Preference,
        int CastSize,
        int ImpactSize);
}
