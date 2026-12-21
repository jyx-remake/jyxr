using Game.Core.Affix;
using Game.Core.Battle;
using Game.Core.Definitions;

namespace Game.Presentation.Battle;

// Recompute from active sources at view commit. A refresh or a replacement need not emit a removal.
public sealed record BattleAppearance(
    BattleTint? Tint, BattleOpacity? Transparency, BattleGlow? Glow, BattleParticles? Particles = null,
    BattleAura? Aura = null, BattleMarker? Marker = null, BattleEffectScene? Scene = null,
    IReadOnlyList<BattleTriggerSource>? Triggers = null, BattleShield? Shield = null)
{
    public BattleTriggerSource? Periodic => Triggers?.FirstOrDefault(source => source.Trigger.Interval.HasValue);

    // Only changes in preset membership count. A refresh, a second provider or a change of priority
    // cannot replay an entrance. At most one transient is shown, preferring the incoming effect.
    public static BattleTriggerChange? Transition(BattleAppearance? previous, BattleAppearance? current)
    {
        var before = previous?.Triggers ?? [];
        var after = current?.Triggers ?? [];
        foreach (var source in after)
            if (source.Trigger.Enter && !before.Any(old => old.Id == source.Id))
                return new(source, Exiting: false);
        foreach (var source in before)
            if (source.Trigger.Exit && !after.Any(next => next.Id == source.Id))
                return new(source, Exiting: true);
        return null;
    }

    public static BattleAppearance? Resolve(BattleUnit unit, bool enabled)
    {
        if (!enabled || !unit.IsAlive) return null;

        var sources = unit.Character.Projection.BattleVisuals;
        if (sources.Count == 0 && unit.Buffs.Count == 0) return null;

        var temporary = unit.ActiveBuffs.SelectMany(buff => buff.Definition.Affixes.OfType<BattleVisualAffix>());
        // Stable tie-break across refreshes, independent of buff insertion order.
        var ordered = sources.Concat(temporary)
            .OrderByDescending(source => source.Priority)
            .ThenBy(source => source.VisualEffect, StringComparer.Ordinal);

        BattleTint? tint = null;
        BattleOpacity? transparency = null;
        BattleGlow? glow = null;
        BattleParticles? particles = null;
        BattleAura? aura = null;
        BattleShield? shield = null;
        BattleMarker? marker = null;
        BattleEffectScene? scene = null;
        List<BattleTriggerSource>? triggers = null;
        var hasEffects = false;
        foreach (var source in ordered)
        {
            hasEffects = true;
            foreach (var effect in source.Preset.Effects)
            {
                switch (effect)
                {
                    case BattleTint color: tint ??= color; break;
                    case BattleOpacity alpha: transparency ??= alpha; break;
                    case BattleGlow light: glow ??= light; break;
                    case BattleParticles emission: particles ??= emission; break;
                    case BattleAura ring: aura ??= ring; break;
                    case BattleShield shell: shield ??= shell; break;
                    case BattleMarker icon: marker ??= icon; break;
                    case BattleEffectScene custom: scene ??= custom; break;
                    case BattleVisualTrigger trigger:
                        triggers ??= [];
                        if (!triggers.Any(entry => entry.Id == source.VisualEffect))
                            triggers.Add(new(source.VisualEffect, trigger));
                        break;
                }
            }
        }
        return hasEffects ? new(tint, transparency, glow, particles, aura, marker, scene, triggers, shield) : null;
    }
}

public sealed record BattleTriggerSource(string Id, BattleVisualTrigger Trigger);
public sealed record BattleTriggerChange(BattleTriggerSource Source, bool Exiting);
