using Game.Core.Model;
using Game.Core.Model.Skills;

namespace Game.Core.Battle;

public enum BattleRuleValue
{
    ActionSpeed, Movement, CastRange, ImpactRange, MpCost, Evasion, Accuracy,
    CriticalChance, SkillDamage, BuffDuration, VictoryExperience, VictorySilver, LegendChance
}

public readonly record struct BattleFighter(
    string Id, string CharacterId, string DefinitionId, int Team, GridPosition Position, int Hp, int Mp, int Rage)
{
    private BattleUnit? Unit { get; init; }
    public bool HasTalent(string id) => Unit?.Character.HasEffectiveTalent(id) == true;
    public int BuffLevel(string id) => Unit?.TryGetBuff(id)?.Level ?? 0;
    public string? EquippedInternalSkillId => Unit?.Character.EquippedInternalSkillId;
    public double GetStat(StatType stat) => Unit?.GetStat(stat) ?? 0;
    public int InternalBalance => Unit?.Character.InternalSkills.FirstOrDefault(s => s.IsEquipped)
        is { } skill ? skill.Yang - skill.Yin : 0;

    internal static BattleFighter From(BattleUnit u) =>
        new(u.Id, u.Character.Id, u.Character.Definition.Id, u.Team, u.Position, u.Hp, u.Mp, u.Rage) { Unit = u };
}

public readonly record struct BattleRuleInput(
    string BattleId, long ActionSerial, BattleRuleSettings Settings, IModFieldReader? Fields,
    BattleRuleValue Kind, double Value, BattleFighter? Source, BattleFighter? Target, string? ContentId)
{
    public WeaponType? WeaponType { get; init; }
    public string? SkillName { get; init; }
    public SkillKind? SkillKind { get; init; }
    public bool IsLegend { get; init; }
    public int LivingPlayerCount { get; init; }
    public int LivingAllyCount { get; init; }
    /// <summary>1 or 0 for a resolved hit. Estimates supply the critical share of expected damage.</summary>
    public double CriticalDamageShare { get; init; }
}

public sealed record BattleVictoryInput(
    string BattleId, long ActionSerial, BattleRuleSettings Settings, IModFieldReader? Fields,
    IReadOnlyList<BattleFighter> Units, BattleOutcome Outcome);

/// <summary>Each pure callback sees the previous result. Only Core applies changes to battle state.</summary>
public sealed class BattleRuleSet
{
    internal sealed record Step(string Owner, Func<BattleRuleInput, double>? Adjust,
        Func<BattleVictoryInput, BattleOutcome>? Victory);

    internal Step[] Steps { get; private init; } = [];
    internal IReadOnlySet<(Affix.ProviderKind Kind, string Id, int Index)> Cues { get; private init; } =
        new HashSet<(Affix.ProviderKind, string, int)>();

    public BattleRuleSet WithHookCues(IEnumerable<(Affix.ProviderKind Kind, string Id, int Index)> cues) =>
        new() { Steps = Steps, TargetFactory = TargetFactory, Cues = Cues.Concat(cues).ToHashSet() };
    internal Func<IBattleTargetPolicy>? TargetFactory { get; private init; }

    public BattleRuleSet WithTargetPolicy(Func<IBattleTargetPolicy> factory) =>
        new() { Steps = Steps, Cues = Cues, TargetFactory = factory ?? throw new ArgumentNullException(nameof(factory)) };

    public BattleRuleSet Then(string owner, Func<BattleRuleInput, double>? adjust = null,
        Func<BattleVictoryInput, BattleOutcome>? victory = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        if (adjust == null && victory == null) throw new ArgumentException("Missing battle rule.");
        return new() { Steps = [.. Steps, new(owner, adjust, victory)], Cues = Cues, TargetFactory = TargetFactory };
    }
}

internal sealed class BattleRulePipeline(BattleState state, BattleRuleSet? rules,
    string battleId, IModFieldReader? fields, Action<string>? warn)
{
    internal IBattleFormula Formula => state.Formula;

    internal bool EmitsCue(Affix.HookAffix hook) =>
        rules?.Cues.Contains((hook.SourceKind, hook.SourceId, hook.SourceAffixOrder)) == true;

    internal double Resolve(BattleRuleValue kind, double value, double max, BattleUnit? source = null,
        BattleUnit? target = null, string? contentId = null, double min = 0, SkillInstance? skill = null,
        double criticalDamageShare = 0)
    {
        if (rules == null || rules.Steps.Length == 0) return value;
        var input = new BattleRuleInput(battleId, state.ActionSerial, state.RuleSettings, fields, kind, value,
            source == null ? null : BattleFighter.From(source), target == null ? null : BattleFighter.From(target), contentId)
        {
            WeaponType = skill?.WeaponType, SkillName = skill?.Name, IsLegend = skill is LegendSkillInstance,
            SkillKind = skill?.SkillKind,
            LivingPlayerCount = kind == BattleRuleValue.SkillDamage
                ? state.Units.Count(u => u.IsAlive && u.Team == state.RuleSettings.PlayerTeam) : 0,
            CriticalDamageShare = criticalDamageShare,
            LivingAllyCount = kind == BattleRuleValue.SkillDamage && source != null
                ? state.Units.Count(u => u.IsAlive && u.Team == source.Team && u != source) : 0
        };
        foreach (var step in rules.Steps)
        {
            if (step.Adjust == null) continue;
            try
            {
                var next = step.Adjust(input with { Value = value });
                if (next == value) continue;
                if (!double.IsFinite(next) || next < min || next > max ||
                    (kind is not (BattleRuleValue.ActionSpeed or BattleRuleValue.Evasion or BattleRuleValue.Accuracy
                        or BattleRuleValue.CriticalChance or BattleRuleValue.LegendChance) && next != Math.Truncate(next)))
                    throw new InvalidOperationException($"Invalid value {next}.");
                value = next;
            }
            catch (Exception error) { warn?.Invoke($"Ignoring {step.Owner} rule {kind}: {error.Message}"); }
        }
        return value;
    }

    internal BattleOutcome Victory(BattleOutcome result)
    {
        if (rules == null || !rules.Steps.Any(x => x.Victory != null)) return result;
        var units = Array.AsReadOnly(state.Units.Select(BattleFighter.From).ToArray());
        foreach (var step in rules.Steps)
        {
            if (step.Victory == null) continue;
            try
            {
                var next = step.Victory(new(battleId, state.ActionSerial, state.RuleSettings, fields, units, result));
                if (next == result) continue;
                if (next == BattleOutcome.Draw || (next is { Kind: BattleOutcomeKind.Winner, WinningTeam: int team }
                    && units.Any(u => u.Team == team))) result = next;
                else throw new InvalidOperationException("Invalid outcome or attempt to reopen a finished battle.");
            }
            catch (Exception error) { warn?.Invoke($"Ignoring {step.Owner} victory rule: {error.Message}"); }
        }
        return result;
    }
}
