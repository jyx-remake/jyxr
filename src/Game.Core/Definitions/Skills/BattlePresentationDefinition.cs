using System.Text.Json.Serialization;

namespace Game.Core.Definitions.Skills;

public enum BattleImpactMode
{
    [JsonStringEnumMemberName("cells")] Cells,
    [JsonStringEnumMemberName("targets")] Targets,
    [JsonStringEnumMemberName("center")] Center,
    [JsonStringEnumMemberName("caster")] Caster,
}

// Keep missing values through every skill layer. Defaults are resolved only at playback.
public sealed record HitMotionDefinition(float? Recoil = null, float? Flash = null, double? Seconds = null)
{
    public HitMotionDefinition Overlay(HitMotionDefinition? value) =>
        value is null or { Recoil: null, Flash: null, Seconds: null } ? this :
            new(value.Recoil ?? Recoil, value.Flash ?? Flash, value.Seconds ?? Seconds);
}

public sealed record AttackMotionDefinition(float? Windup = null, float? Lunge = null)
{
    public AttackMotionDefinition Overlay(AttackMotionDefinition? value) =>
        value is null or { Windup: null, Lunge: null } ? this :
            new(value.Windup ?? Windup, value.Lunge ?? Lunge);
}

public sealed record BattlePresentationDefinition(
    HitMotionDefinition? Hit = null,
    HitMotionDefinition? CriticalHit = null,
    AttackMotionDefinition? Attack = null,
    BattleImpactMode? ImpactMode = null)
{
    public static BattlePresentationDefinition None { get; } = new();

    public BattlePresentationDefinition Overlay(BattlePresentationDefinition? value) =>
        value is null ? this : new(
            Hit?.Overlay(value.Hit) ?? value.Hit,
            CriticalHit?.Overlay(value.CriticalHit) ?? value.CriticalHit,
            Attack?.Overlay(value.Attack) ?? value.Attack,
            value.ImpactMode ?? ImpactMode);
}
