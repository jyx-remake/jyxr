using Game.Core.Affix;
using Game.Core.Definitions.Skills;
using Game.Core.Model;
using Game.Core.Model.Skills;

namespace Game.Core.Battle;

public sealed record ProtectionEvent(string GuardId, string WardId, ProtectionKind Kind, int Amount)
    : BattleMessage(GuardId);

internal sealed record GuardRule(BattleUnit Owner, ActiveAffixEntry Entry, BattleUnit? Protected = null)
{
    public ProtectionAffix Rule => (ProtectionAffix)Entry.Definition;
    private (BattleUnit, AffixOrigin, int) Key => (Protected ?? Owner, Entry.Origin, Entry.AffixOrder);
    private long Window(BattleState state) => Entry.Origin is BuffAffixOrigin
        ? -1 : state.Tick / BattleEngine.TimelineTicksPerRound;

    public bool Available(BattleState state)
    {
        if (!Owner.IsAlive || Owner.HasBuff(BattleContentIds.Stun) ||
            Owner.Hp < Rule.MinHp * Owner.MaxHp) return false;
        return Rule.Limit == 0 || !state.ProtectionUses.TryGetValue(Key, out var used) ||
            used.Round != Window(state) || used.Count < Rule.Limit;
    }

    public void Commit(BattleState state, BattleUnit ward, int amount)
    {
        if (Rule.Limit > 0)
        {
            long window = Window(state);
            var used = state.ProtectionUses.GetValueOrDefault(Key);
            state.ProtectionUses[Key] = (window, used.Round == window ? used.Count + 1 : 1);
            if (state.ProtectionUses[Key].Count >= Rule.Limit && Entry.Origin is BuffAffixOrigin origin)
            {
                var bearer = Protected ?? Owner;
                var buff = bearer.TryGetBuff(origin.BuffId);
                if (buff?.AppliedAtActionSerial == origin.AppliedAtActionSerial &&
                    buff.Definition.Affixes.Count == 1 && bearer.RemoveBuff(buff))
                {
                    state.ProtectionUses.Remove(Key);
                    state.AddMessage(new BattleFact(BattleFactKind.BuffRemoved, bearer.Id, detail: origin.BuffId));
                }
            }
        }
        state.AddMessage(new ProtectionEvent(Owner.Id, ward.Id, Rule.Kind, amount));
    }

    public bool Matches(SkillInstance skill) => Rule.ExceptSkills is not { } ids ||
        (!ids.Contains(skill.Id) && !ids.Contains(skill.SourceSkillId));

    public bool Covers(BattleUnit ward, GridPosition from) =>
        (Protected == null || Protected == ward) &&
        ward != Owner && ward.Team == Owner.Team && ward.IsAlive &&
        from.ManhattanDistanceTo(ward.Position) <= Rule.Range &&
        ward.Hp <= Rule.WardHp * ward.MaxHp &&
        (Rule.Allies is null || Rule.Allies.Contains(ward.Character.Definition.Id));
}

internal readonly record struct GuardPlan(GuardRule? Aura, GuardRule? Transfer)
{
    public int Reduced(int amount) => Aura == null ? amount : amount - (int)(amount * Aura.Rule.Ratio);
    public int Portion(int amount) => Transfer == null ? 0 : (int)(amount * Transfer.Rule.Ratio);
}

// Created once per AI search or damage application. A preview never rolls dice or spends a charge.
public sealed class BattleProtection
{
    private readonly BattleState _state;
    private readonly GuardRule[] _rules;

    public BattleProtection(BattleState state)
    {
        _state = state;
        _rules = state.Units.Where(u => u.IsAlive)
            .SelectMany(u => u.Character.Projection.Affixes.Protections.Concat(u.GetLocalBattleProjection().Protections)
                .Select(e => Bind(state, u, e))).OfType<GuardRule>()
            .Where(g => g.Available(state))
            .OrderByDescending(g => g.Rule.Priority)
            .ThenBy(g => g.Owner.Id, StringComparer.Ordinal).ToArray();
    }

    private static GuardRule? Bind(BattleState state, BattleUnit bearer, ActiveAffixEntry entry)
    {
        if (entry.Definition is not ProtectionAffix { Kind: ProtectionKind.Escort })
            return new GuardRule(bearer, entry);
        if (entry.Origin is not BuffAffixOrigin origin || bearer.TryGetBuff(origin.BuffId) is not { } buff ||
            state.TryGetUnit(buff.SourceUnitId) is not { } guard || guard == bearer || guard.Team != bearer.Team)
            return null;
        return new GuardRule(guard, entry, bearer);
    }

    internal bool CanCover(BattleUnit guard, BattleUnit ward, GridPosition from) =>
        _rules.Any(g => g.Owner == guard &&
            g.Rule.Kind is ProtectionKind.Intercept or ProtectionKind.Escort or ProtectionKind.Share or ProtectionKind.Aura &&
            g.Covers(ward, from));

    internal GuardPlan Plan(BattleUnit source, BattleUnit target, SkillInstance skill, IReadOnlyList<BattleUnit> targets)
    {
        if (!_state.AreEnemies(source, target) ||
            _rules.Any(g => g.Owner == source && g.Rule.Kind == ProtectionKind.Pierce && g.Matches(skill)))
            return default;
        GuardRule? aura = null, transfer = null;
        foreach (var g in _rules)
        {
            if (!g.Covers(target, g.Owner.Position) || !g.Matches(skill)) continue;
            switch (g.Rule.Kind)
            {
                case ProtectionKind.Aura when g.Rule.Ratio > (aura?.Rule.Ratio ?? 0):
                    aura = g;
                    break;
                case ProtectionKind.Escort when !targets.Contains(g.Owner):
                case ProtectionKind.Intercept when !targets.Contains(g.Owner):
                case ProtectionKind.Share:
                    transfer ??= g;
                    break;
            }
        }
        return new(aura, transfer);
    }

    private bool Immune(BattleUnit actor, SkillInstance skill) =>
        _rules.Any(g => g.Owner == actor && g.Rule.Kind == ProtectionKind.IgnoreTaunt && g.Matches(skill));

    internal double Attraction(BattleUnit actor, SkillInstance skill, GridPosition from, IReadOnlyList<BattleUnit> targets)
    {
        if (Immune(actor, skill)) return 0;
        foreach (var g in _rules)
            if (g.Rule.Kind == ProtectionKind.Taunt && _state.AreEnemies(actor, g.Owner) &&
                g.Matches(skill) && targets.Contains(g.Owner) &&
                from.ManhattanDistanceTo(g.Owner.Position) <= g.Rule.Range) return g.Rule.Ratio;
        return 0;
    }

    internal static bool IsEscort(SkillInstance skill) =>
        skill is SpecialSkillInstance special && special.Definition.Effects?.OfType<ApplyBuffBattleEffectDefinition>()
            .Any(b => b.Target is TargetBattleUnitSelectorDefinition &&
                b.Buff?.Affixes.Any(a => a is ProtectionAffix { Kind: ProtectionKind.Escort }) == true) == true;

    internal bool CanEscort(BattleUnit actor, GridPosition target) =>
        _state.Units.Any(u => u != actor && u.Team == actor.Team && u.IsAlive && u.Position == target);

    internal GuardRule? Forced(BattleUnit actor, SkillInstance skill, GridPosition from,
        IReadOnlySet<GridPosition> cells, int size)
    {
        if (skill is SpecialSkillInstance { Definition.Intent: SpecialSkillIntent.Support } || Immune(actor, skill))
            return null;
        foreach (var g in _rules)
        {
            if (g.Rule.Kind != ProtectionKind.Challenge || !_state.AreEnemies(actor, g.Owner) ||
                !g.Matches(skill) || from.ManhattanDistanceTo(g.Owner.Position) > g.Rule.Range) continue;
            foreach (var cell in cells)
                if (BattleEngine.GetImpactPositions(from, cell, skill.ImpactType, size).Contains(g.Owner.Position))
                    return g;
        }
        return null;
    }

    public IReadOnlySet<GridPosition> Allowed(BattleUnit actor, SkillInstance skill, GridPosition from,
        IReadOnlySet<GridPosition> cells, int size)
    {
        if (IsEscort(skill)) return cells.Where(c => CanEscort(actor, c)).ToHashSet();
        var forced = Forced(actor, skill, from, cells, size);
        return forced == null ? cells : cells.Where(c =>
            BattleEngine.GetImpactPositions(from, c, skill.ImpactType, size).Contains(forced.Owner.Position)).ToHashSet();
    }
}
