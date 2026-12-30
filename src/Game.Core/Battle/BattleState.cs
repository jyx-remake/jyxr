using Game.Core.Model;

namespace Game.Core.Battle;

public sealed class BattleState
{
    private readonly List<BattleUnit> _units;
    internal Dictionary<(string Unit, string Key), int> Variables { get; } = [];
    public int ReadUnitVariable(BattleUnit unit, string key)
    {
        ArgumentNullException.ThrowIfNull(unit);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        if (!_units.Contains(unit)) throw new InvalidOperationException("Unit belongs to another battle.");
        return Variables.GetValueOrDefault((unit.Id, key));
    }

    public BattleActionPolicy ActionPolicy { get; init; } = BattleActionScope.Allow;
    public IBattleFormula Formula { get; init; } = StandardBattleFormula.Default;
    public BattleEffectServices? EffectServices { internal get; init; }

    internal void AddSummon(BattleUnit unit)
    {
        if (!Grid.IsWalkable(unit.Position) || IsOccupied(unit.Position) || TryGetUnit(unit.Id) != null)
            throw new InvalidOperationException("Invalid summoned unit placement.");
        unit.Rules = Rules;
        unit.BindProjectionResolver(ProjectionResolver);
        _units.Add(unit);
        AddMessage(new BattleFact(BattleFactKind.UnitSummoned, unit.Id, detail: unit.Character.Definition.Id));
    }
    private List<BattleMessage>? _commandMessages;
    private int _commandDepth;
    private int _effectDepth;
    private long _effectSequence;

    public BattleState(
        BattleGrid grid,
        IEnumerable<BattleUnit> units,
        BattleRuleSettings? ruleSettings = null,
        BattleRuleSet? rules = null, string battleId = "", IModFieldReader? fields = null,
        Action<string>? warn = null)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(units);

        BattleId = battleId ?? string.Empty;
        Rules = new(this, rules, BattleId, fields, warn);
        Grid = grid;
        TargetPolicy = rules?.TargetFactory?.Invoke();
        RuleSettings = ruleSettings ?? BattleRuleSettings.Neutral;
        _units = units.ToList();
        InitialUnits = _units.ToArray();
        if (_units.Count == 0)
        {
            throw new ArgumentException("Battle must contain at least one unit.", nameof(units));
        }

        foreach (var unit in _units)
        {
            if (!Grid.IsWalkable(unit.Position))
            {
                throw new InvalidOperationException($"Unit '{unit.Id}' starts on an invalid cell '{unit.Position}'.");
            }
        }

        var duplicatedPosition = _units
            .Where(static unit => unit.IsAlive)
            .GroupBy(static unit => unit.Position)
            .FirstOrDefault(static group => group.Count() > 1);
        if (duplicatedPosition is not null)
        {
            throw new InvalidOperationException($"Multiple units start on cell '{duplicatedPosition.Key}'.");
        }

        ScopedEffects = new ScopedBattleEffectRegistry();
        ProjectionResolver = new BattleEffectProjectionResolver(this);
        foreach (var unit in _units)
        {
            unit.Rules = Rules;
            unit.BindProjectionResolver(ProjectionResolver);
        }
    }

    internal BattleRulePipeline Rules { get; }

    public string BattleId { get; }

    public IBattleTargetPolicy? TargetPolicy { get; }

    public BattleGrid Grid { get; }

    public BattleRuleSettings RuleSettings { get; }

    public ScopedBattleEffectRegistry ScopedEffects { get; }

    public BattleEffectProjectionResolver ProjectionResolver { get; }

    public IReadOnlyList<BattleUnit> InitialUnits { get; }
    public IReadOnlyList<BattleUnit> Units => _units;

    public BattleActionContext? CurrentAction { get; internal set; }

    public long Tick { get; internal set; }

    public long ActionSerial { get; internal set; }

    public bool HasStarted { get; internal set; }

    public BattleExecutionScope? CurrentExecutionScope { get; private set; }

    public BattleUnit GetUnit(string unitId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(unitId);
        return _units.First(unit => string.Equals(unit.Id, unitId, StringComparison.Ordinal));
    }

    public BattleUnit? TryGetUnit(string unitId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(unitId);
        return _units.FirstOrDefault(unit => string.Equals(unit.Id, unitId, StringComparison.Ordinal));
    }

    public BattleUnit? GetUnitAt(GridPosition position, string? ignoredUnitId = null) =>
        _units.FirstOrDefault(unit =>
            unit.IsAlive &&
            unit.Position == position &&
            !string.Equals(unit.Id, ignoredUnitId, StringComparison.Ordinal));

    public bool IsOccupied(GridPosition position, string? ignoredUnitId = null) =>
        GetUnitAt(position, ignoredUnitId) is not null;

    public bool AreEnemies(BattleUnit first, BattleUnit second) => first.Team != second.Team;

    public IReadOnlyList<BattleUnit> GetLivingUnits() =>
        _units.Where(static unit => unit.IsAlive).ToList();

    internal void AddMessage(BattleMessage message)
    {
        if (_commandMessages is null)
        {
            throw new InvalidOperationException("Battle messages can only be emitted while a command is executing.");
        }

        _commandMessages.Add(message);
    }

    internal BattleCommandScope BeginCommand()
    {
        _commandMessages ??= [];
        _commandDepth++;
        return new BattleCommandScope(this, _commandMessages.Count);
    }

    internal sealed class BattleCommandScope(BattleState state, int startIndex) : IDisposable
    {
        private bool _disposed;

        public IReadOnlyList<BattleMessage> Messages =>
            state._commandMessages?.Skip(startIndex).ToArray() ?? [];

        public void Dispose()
        {
            if (_disposed) return;
            state._commandDepth--;
            if (state._commandDepth == 0) state._commandMessages = null;
            _disposed = true;
        }
    }

    internal IDisposable EnterEffect(string ruleSource)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ruleSource);
        const int maxEffectDepth = 64;
        if (_effectDepth >= maxEffectDepth)
        {
            throw new InvalidOperationException($"Battle effect chain exceeded maximum depth '{maxEffectDepth}'.");
        }

        var parent = CurrentExecutionScope;
        _effectDepth++;
        CurrentExecutionScope = new BattleExecutionScope(
            ++_effectSequence,
            parent?.Sequence,
            _effectDepth,
            ruleSource);
        return new EffectScope(this, parent);
    }

    private sealed class EffectScope(BattleState state, BattleExecutionScope? parent) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            state._effectDepth--;
            state.CurrentExecutionScope = parent;
            _disposed = true;
        }
    }
}
