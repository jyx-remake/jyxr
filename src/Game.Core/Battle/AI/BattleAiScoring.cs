using Game.Core.Definitions;
using Game.Core.Definitions.Skills;
using Game.Core.Model;
using Game.Core.Model.Skills;

namespace Game.Core.Battle;

public readonly record struct BattleAiScore(
    double Attack, double Finish, double Area, double Control, double Support, double Preference,
    double FriendlyFire, double Resource, double Danger, double Distance, double Protection, double Rest)
{
    public double Total => Attack + Finish + Area + Control + Support + Preference +
        FriendlyFire + Resource + Danger + Distance + Protection + Rest;
}

// One snapshot per decision. Threats reflect skills usable from current positions, not future turns.
internal sealed class BattleAiScoring
{
    private readonly BattleUnit _unit;
    private readonly BattleProtection _protection;
    private readonly BattleAiProfile _style;
    private readonly bool _hasAttack;
    private readonly double _recovery;
    private readonly Dictionary<GridPosition, int> _threats = [];
    private readonly HashSet<GridPosition> _sharedThreat = [];
    private readonly HashSet<BattleUnit> _attackers = [];
    private readonly BattleUnit? _ward;
    private readonly double _hp;
    public bool Retreat { get; }

    public BattleAiScoring(BattleEngine engine, BattleState state, BattleUnit unit, bool hasAttack)
    {
        _unit = unit;
        _protection = new BattleProtection(state);
        _style = unit.EffectiveStyle;
        _hasAttack = hasAttack;
        _hp = (double)unit.Hp / unit.MaxHp;
        Retreat = _hp * 100 < _style.RestHpPercent;
        var recovery = BattleRestCalculator.EstimateAverage(unit);
        _recovery = recovery.Hp * (double)_style.Survival / unit.MaxHp +
            recovery.Mp * .25 * _style.ResourceSaving / Math.Max(1, unit.MaxMp);
        if (unit.AiType == BattleAiType.RestOnly || (!hasAttack && !Retreat)) return;

        var allies = state.Units.Where(t => t.IsAlive && t != unit && !state.AreEnemies(unit, t)).ToArray();
        foreach (var enemy in state.Units.Where(t => t.IsAlive && state.AreEnemies(unit, t)))
        {
            var cells = new HashSet<GridPosition>();
            foreach (var skill in BattleSkillCatalog.CollectSelectableSkills(enemy))
            {
                if (skill is SpecialSkillInstance { Definition.Intent: SpecialSkillIntent.Support } ||
                    !engine.EvaluateSkillAvailability(state, enemy.Id, skill).IsAvailable) continue;
                var range = BattleSkillTargeting.ResolveEffectiveCastSize(enemy, skill);
                var size = BattleSkillTargeting.ResolveEffectiveImpactSize(enemy, skill);
                var cellsInRange = BattleSkillTargeting.EnumerateCastTargets(
                    enemy.Position, range, skill.CanCastAtSelf, state.Grid);
                foreach (var target in _protection.Allowed(enemy, skill, enemy.Position, cellsInRange, size))
                {
                    var impact = BattleEngine.GetImpactPositions(enemy.Position, target, skill.ImpactType, size);
                    cells.UnionWith(impact);
                    if (impact.Count > 1 && allies.Any(a => impact.Contains(a.Position)))
                        _sharedThreat.UnionWith(impact);
                }
            }
            foreach (var cell in cells)
                _threats[cell] = _threats.GetValueOrDefault(cell) + 1;
            if (allies.Any(a => cells.Contains(a.Position))) _attackers.Add(enemy);
        }
        _ward = allies.Where(a => _threats.ContainsKey(a.Position))
            .MinBy(a => (double)a.Hp / a.MaxHp);
    }

    public BattleAiScore Score(BattleTurnCandidate c)
    {
        var e = c.Evaluation;
        var p = _style;
        var position = c.Plan.MoveDestination;
        var rest = c.Plan.MainAction.Kind == BattleMainActionKind.Rest;
        var attack = p.Attack * (e.DamageShare + (e.EnemyHitCount > 0 ? .12 : 0));
        attack += c.Attraction * p.Attack * (1 - p.Kill / 200d);
        var finish = p.Kill * (1.25 * e.EnemyKills + .35 * e.WoundedTarget);
        var area = p.AreaAttack * .24 * Math.Max(0, e.EnemyHitCount - 1);
        var control = p.Control * .32 * e.Control;
        var support = p.Support * .52 * e.Support;
        if (c.IsSupport && _hasAttack && c.MpCost > 0)
            support *= Math.Clamp((double)(_unit.Mp - c.MpCost) / c.MpCost, .3, 1);
        // Keep a guaranteed finishing blow valuable even when it uses a secondary technique.
        var preference = (c.Preference - 1) * (attack + area + control + support);
        var friendlyFire = -150 * e.FriendlyShare - 220 * e.AllyKills - 75 * e.Harm;
        var resource = -p.ResourceSaving * (.45 * c.MpCost / Math.Max(1, _unit.MaxMp) +
            .35 * c.MpCost / Math.Max(1, _unit.Mp) +
            .18 * c.RageCost / BattleUnit.MaxRage);
        var threats = _threats.GetValueOrDefault(position);
        var danger = -p.Survival * (.07 + .09 * (1 - _hp)) * Math.Min(4, threats);
        if (_sharedThreat.Contains(position)) danger -= .12 * p.Survival;
        var distance = 0d;
        var protection = 0d;
        if (!rest && !c.IsSupport)
        {
            if (p.PreferredDistance > 0)
                distance = -2.5 * Math.Abs(c.DistanceToNearestEnemy - p.PreferredDistance);
            if (c.Targets!.Any(_attackers.Contains))
                protection = .18 * p.Protection;
        }
        if (_ward is not null)
        {
            protection += p.Protection * .3 / Math.Max(1, position.ManhattanDistanceTo(_ward.Position));
            if (_protection.CanCover(_unit, _ward, position))
                protection += p.Protection * (.15 + .3 * (1 - (double)_ward.Hp / _ward.MaxHp));
        }

        // Don't stall outside attack range to avoid a threat. Close in unless recovering.
        if (!_hasAttack && !Retreat)
        {
            danger = 0;
            protection = 0;
            distance = -4 * c.DistanceToNearestEnemy;
        }
        var recovery = !rest ? 0 : Retreat ? _recovery + .17 * p.Survival :
            _hasAttack ? -65 + Math.Min(10, _recovery) : -5;
        return new(attack, finish, area, control, support, preference, friendlyFire,
            resource, danger, distance, protection, recovery);
    }
}
