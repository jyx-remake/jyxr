using System.Text.Json.Serialization;

namespace Game.Core.Definitions.Skills;

public enum BattleImpactMode
{
    [JsonStringEnumMemberName("cells")] Cells,
    [JsonStringEnumMemberName("targets")] Targets,
    [JsonStringEnumMemberName("center")] Center,
    [JsonStringEnumMemberName("caster")] Caster,
}

public sealed record HitMotion(float Recoil = 0, float Flash = 0, double Seconds = 0.16);
public sealed record AttackMotion(float Windup = 0, float Lunge = 0);

public sealed record BattlePresentationDefinition(
    HitMotion? Hit = null,
    HitMotion? CriticalHit = null,
    AttackMotion? Attack = null,
    BattleImpactMode? ImpactMode = null)
{
    public static BattlePresentationDefinition None { get; } = new();

    public BattlePresentationDefinition Overlay(BattlePresentationDefinition? value) =>
        value is null ? this : new(
            value.Hit ?? Hit,
            value.CriticalHit ?? CriticalHit,
            value.Attack ?? Attack,
            value.ImpactMode ?? ImpactMode);
}
