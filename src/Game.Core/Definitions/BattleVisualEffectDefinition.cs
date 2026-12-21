using System.Text.Json.Serialization;

namespace Game.Core.Definitions;

public sealed record BattleVisualEffectDefinition(string Id, IReadOnlyList<BattleVisualLayer> Effects);

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(BattleTint), "人物染色")]
[JsonDerivedType(typeof(BattleOpacity), "透明")]
[JsonDerivedType(typeof(BattleGlow), "呼吸发光")]
[JsonDerivedType(typeof(BattleParticles), "粒子")]
[JsonDerivedType(typeof(BattleAura), "脚底光环")]
[JsonDerivedType(typeof(BattleShield), "光盾")]
[JsonDerivedType(typeof(BattleMarker), "头顶标记")]
[JsonDerivedType(typeof(BattleVisualTrigger), "触发动画")]
[JsonDerivedType(typeof(BattleEffectScene), "自定义场景")]
public abstract record BattleVisualLayer;

public sealed record BattleTint(string Color, float Strength = 0.25f) : BattleVisualLayer;
public sealed record BattleOpacity(float Opacity = 0.65f) : BattleVisualLayer;
public sealed record BattleGlow(string Color, float Strength = 0.3f, double Seconds = 2) : BattleVisualLayer;

public sealed record BattleParticles(
    string Preset,
    string Color,
    string Position = "身体",
    int Density = 12,
    float Size = 1,
    float Opacity = 0.8f,
    float Speed = 1) : BattleVisualLayer;

public sealed record BattleAura(string Color, float Size = 1, float Opacity = 0.8f, double Seconds = 4)
    : BattleVisualLayer;

public sealed record BattleShield(string Color, float Size = 1, float Opacity = 0.35f, double Seconds = 2)
    : BattleVisualLayer;

public sealed record BattleMarker(string Icon) : BattleVisualLayer;

public sealed record BattleVisualTrigger(
    string Color, bool Enter = true, bool Exit = true, double? Interval = null, double Seconds = 0.6)
    : BattleVisualLayer;

public sealed record BattleEffectScene(string Scene, string Position = "脚底") : BattleVisualLayer;
