using Game.Core.Abstractions;
using Game.Core.Affix;
using Game.Core.Model;
using Game.Core.Model.Character;
using Game.Core.Model.Skills;
using Game.Core.Persistence;

namespace Game.Core.Battle;

public sealed record BattleEffectServices(IContentRepository Content, GameConfig Config, Func<int, bool> GrantSilver);

public interface IBattleMutationContext : IBattleEffectContext
{
    GridPosition? Aim { get; }
    int? DamageAmount { get; }
    IReadOnlyList<BattleUnit> CastTargets { get; }
    BattleEffectActions Actions { get; }
}

public sealed class BattleEffectActions
{
    private readonly BattleHookContext _context;
    private readonly BattleActionScope _scope;

    internal BattleEffectActions(BattleHookContext context)
    {
        _context = context;
        _scope = new(context.State, context.Unit, context.Timing);
    }

    private BattleState State => _scope.Active;

    public int Read(BattleUnit unit, string key) => State.ReadUnitVariable(unit, key);

    public void Write(BattleUnit unit, string key, int value)
    {
        _scope.Require(BattleOperation.Variable, unit);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        State.Variables[(unit.Id, key)] = value;
    }

    public bool GrantSilver(int amount)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(amount, 1);
        if (_scope.Require(BattleOperation.Currency).EffectServices?.GrantSilver(amount) != true) return false;
        State.AddMessage(new BattleFact(BattleFactKind.SilverGranted, _context.Unit.Id, detail: amount.ToString()));
        return true;
    }

    public void AddGauge(BattleUnit target, int amount)
    {
        _scope.Require(BattleOperation.Resource, target);
        BattleResourceResolver.AddActionGauge(State, target, amount, _context.Timing);
    }

    public void AddRage(BattleUnit target, int amount)
    {
        _scope.Require(BattleOperation.Resource, target);
        BattleResourceResolver.AddRage(State, target, amount, _context.Timing);
    }

    public int Damage(BattleUnit target, int amount)
    {
        _scope.Require(BattleOperation.Resource, target);
        return _context.Damage(target, amount);
    }

    public int DrainMp(BattleUnit target, int amount)
    {
        _scope.Require(BattleOperation.Resource, target);
        return _context.DamageMp(target, amount);
    }

    public int DrainHp(BattleUnit target, int amount)
    {
        _scope.Require(BattleOperation.Resource, target);
        ArgumentOutOfRangeException.ThrowIfNegative(amount);
        var loss = Math.Min(amount, Math.Max(0, target.Hp - 1));
        return loss == 0 ? 0 : _context.Engine.ApplyHpLoss(State, _context.Unit, target, loss, _context.Timing);
    }

    public int Recover(BattleUnit target, BattleRecoveryKind kind, int amount)
    {
        _scope.Require(BattleOperation.Resource, target);
        if (!target.IsAlive) return 0;
        var restored = _context.Engine.RecoveryResolver.Apply(State, _context.Unit, target, kind, amount).ActualAmount;
        State.AddMessage(new BattleFact(kind == BattleRecoveryKind.Hp ? BattleFactKind.Healed : BattleFactKind.MpRecovered,
            target.Id, _context.Timing, detail: restored.ToString()));
        return restored;
    }

    public bool ApplyBuff(BattleUnit target, string id, int level, int turns)
    {
        _scope.Require(BattleOperation.Status, target);
        return _context.Engine.ApplyBuffByEffect(State, _context.Unit, target, id, level, turns);
    }

    public void RemoveBuff(BattleUnit target, string id)
    {
        _scope.Require(BattleOperation.Status, target);
        _context.Engine.BuffResolver.Remove(State, _context.Unit, target, b => b.Definition.Id == id, _context.Timing);
    }

    public bool Move(BattleUnit unit, GridPosition destination)
    {
        _scope.Require(BattleOperation.Position, unit);
        return _context.Engine.TryRelocateByEffect(State, unit, destination);
    }

    public bool Swap(BattleUnit first, BattleUnit second)
    {
        _scope.Require(BattleOperation.Position, first);
        _scope.Require(BattleOperation.Position, second);
        if (first == second || !first.IsAlive || !second.IsAlive) return false;
        (first.Position, second.Position) = (second.Position, first.Position);
        foreach (var unit in new[] { first, second })
            State.AddMessage(new BattleFact(BattleFactKind.Moved, unit.Id, detail: $"{unit.Position.X},{unit.Position.Y}"));
        return true;
    }

    internal static IEnumerable<SkillInstance> Skills(CharacterInstance character) =>
        character.ExternalSkills.Cast<SkillInstance>().Concat(character.InternalSkills)
            .Concat(character.SpecialSkills).Concat(character.GetFormSkills());

    public bool SetCooldown(BattleUnit unit, string skillId, int value)
    {
        _scope.Require(BattleOperation.Cooldown, unit);
        ArgumentOutOfRangeException.ThrowIfNegative(value);
        var skill = Skills(unit.Character).FirstOrDefault(s => s.Id == skillId);
        if (skill == null) return false;
        skill.CurrentCooldown = value;
        State.AddMessage(new BattleFact(BattleFactKind.SkillCooldownChanged, unit.Id, detail: skillId));
        return true;
    }

    public BattleSummons Summons => new(State, _context.Unit, _context.Timing);

    public BattleUnit? Summon(string definitionId, GridPosition position, params string[] talentIds) =>
        Summons.Spawn(position, definitionId, null, talentIds);

    public BattleUnit? Clone(BattleUnit original, GridPosition position, params string[] talentIds)
    {
        if (!State.Units.Contains(original)) throw new InvalidOperationException("Unit belongs to another battle.");
        return original.IsAlive ? Summons.Spawn(position, original.Character.Definition.Id, original, talentIds) : null;
    }

    public bool CastAt(BattleUnit source, SkillInstance skill, GridPosition target)
    {
        _scope.Require(BattleOperation.Cast, source);
        if (!source.IsAlive || skill.Owner != source.Character || !State.Grid.IsWalkable(target)) return false;
        _context.Engine.ExecuteDerivedSkill(State, source, skill, target);
        return true;
    }
}

public sealed class BattleSummons
{
    private readonly BattleUnit _source;
    private readonly BattleActionScope _scope;

    internal BattleSummons(BattleState state, BattleUnit source, HookTiming? timing = null)
    {
        _source = source;
        _scope = new(state, source, timing);
    }

    private BattleState State => _scope.Active;

    public int Round => State.RuleSettings.Round;
    public IReadOnlyList<BattleUnit> LivingUnits => State.GetLivingUnits().ToArray();

    public BattleUnit? Create(string definitionId, GridPosition position,
        Func<CharacterRecord, CharacterRecord>? initialize = null) =>
        Spawn(position, definitionId, null, [], initialize);

    internal BattleUnit? Spawn(GridPosition position, string definitionId, BattleUnit? original, string[] talentIds,
        Func<CharacterRecord, CharacterRecord>? initialize = null)
    {
        _scope.Require(BattleOperation.Summon, original);
        if (!State.Grid.IsWalkable(position) || State.IsOccupied(position)) return null;
        var services = State.EffectServices ?? throw new InvalidOperationException("Summoning requires battle content.");
        var id = $"summon:{State.Units.Count}:{definitionId}";
        var character = original == null
            ? CharacterMapper.CreateInitial(id, services.Content.GetCharacter(definitionId), new(), services.Config)
            : CharacterMapper.FromRecord(CharacterMapper.ToRecord(original.Character) with { Id = id }, services.Content, services.Config);
        if (initialize != null)
        {
            var record = initialize(CharacterMapper.ToRecord(character));
            character = CharacterMapper.FromRecord(record with { Id = id, DefinitionId = definitionId },
                services.Content, services.Config);
        }
        foreach (var talentId in talentIds) character.LearnTalent(services.Content.GetTalent(talentId));
        var unit = new BattleUnit(id, character, _source.Team, position, original?.Facing ?? _source.Facing,
            original?.Hp, original?.Mp, original?.Rage ?? 0);
        if (original != null)
        {
            var cooldowns = BattleEffectActions.Skills(original.Character).ToDictionary(s => (s.SkillKind, s.Id), s => s.CurrentCooldown);
            foreach (var skill in BattleEffectActions.Skills(character)) skill.CurrentCooldown = cooldowns.GetValueOrDefault((skill.SkillKind, skill.Id));
            foreach (var buff in original.ActiveBuffs) unit.TryApplyBuff(buff.Snapshot(original.Id, id));
            unit.AddItemCooldown(original.ItemCooldown);
        }
        State.AddSummon(unit);
        return unit;
    }
}

public sealed partial class BattleEngine
{
    internal int ApplyHpLoss(BattleState state, BattleUnit source, BattleUnit target, int loss, HookTiming timing) =>
        _damageResolver.Apply(state, source, target, loss, runBeforeDamageApplied: false,
            runAfterDamageApplied: false, eventTiming: timing).ActualAmount;

    internal void ExecuteDerivedSkill(BattleState state, BattleUnit unit, SkillInstance skill, GridPosition target)
    {
        using var scope = state.EnterEffect($"derived:{skill.Id}");
        var size = BattleSkillTargeting.ResolveEffectiveImpactSize(unit, skill);
        var cells = ResolveImpactPositions(unit.Position, target, skill.ImpactType, size).Where(state.Grid.IsWalkable).ToHashSet();
        var targets = BattleSkillTargeting.ResolveEffectiveTargets(state, unit, skill, cells);
        var baseSkill = skill is LegendSkillInstance legend ? legend.Parent : skill;
        var cast = BattleSkillCastInfo.Create(baseSkill, skill) with { SourcePosition = unit.Position, TargetPosition = target };
        state.AddMessage(new BattleFact(BattleFactKind.SkillCast, unit.Id, detail: skill.Id, skillCast: cast));
        _skillExecutor.Execute(state, unit, targets, target, BattleSkillExecutionPlanFactory.Create(skill));
    }
}
