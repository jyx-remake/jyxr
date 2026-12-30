using Game.Core.Battle;
using Game.Presentation.Battle;
using Godot;

namespace Game.Godot.UI.Battle;

internal sealed class BattleMotionLayer(BattleVisualPresenterContext context, IBattleMotion motion) : IBattleVisualLayer
{
    private readonly Dictionary<Sprite2D, (Tween Tween, Vector2 Position, Color Color)> _active = [];
    private readonly IBattleStyle? _style = context.Style;

    public void Started()
    {
        if (_style != null) _style.EnabledChanged += OnEnabled;
    }

    private void OnEnabled(bool enabled)
    {
        if (!enabled)
            foreach (var sprite in _active.Keys.ToArray()) Reset(sprite);
    }

    private void Reset(Sprite2D sprite)
    {
        if (!_active.Remove(sprite, out var old)) return;
        if (old.Tween.IsValid()) old.Tween.Kill();
        if (!GodotObject.IsInstanceValid(sprite)) return;
        sprite.Position = old.Position;
        sprite.SelfModulate = old.Color;
    }

    private Tween Start(Sprite2D sprite)
    {
        Reset(sprite);
        var tween = sprite.CreateTween();
        _active[sprite] = (tween, sprite.Position, sprite.SelfModulate);
        return tween;
    }

    public Task ProjectileAsync(BattleVisualCast cast)
    {
        if (context.Board.TryGetUnitView(cast.Actor.Id) is not { } view ||
            cast.Cast.TargetPosition is not { } aim) return Task.CompletedTask;
        if (_style?.Enabled == false) return Task.CompletedTask;
        var baseline = motion.Resolve(cast.Cast);
        var style = _style?.Apply(cast.Cast, baseline) ?? baseline;
        var direction = (context.Board.GetCellCenter(aim) - view.Position).Normalized();
        var sprite = view.CharacterSprite;
        var tween = Start(sprite);
        var time = Math.Clamp(cast.Plan.SkillImpactDelaySeconds - cast.Plan.SkillNameDelaySeconds, .04, .3);
        tween.TweenProperty(sprite, "position", sprite.Position - direction * style.Windup, time * .35);
        tween.TweenProperty(sprite, "position", sprite.Position + direction * style.Lunge, time * .65);
        tween.TweenProperty(sprite, "position", sprite.Position, .09);
        return Task.CompletedTask;
    }

    public Task ImpactAsync(BattleVisualCast cast)
    {
        if (_style?.Enabled == false) return Task.CompletedTask;
        var baseline = motion.Resolve(cast.Cast);
        var style = _style?.Apply(cast.Cast, baseline) ?? baseline;
        foreach (var fact in cast.Messages.OfType<BattleFact>())
        {
            if (fact.Damage is not { Amount: > 0 } damage || damage.SourceUnitId != cast.Actor.Id ||
                context.Board.TryGetUnitView(fact.UnitId) is not { } view) continue;
            var hit = damage.IsCritical ? style.CriticalHit : style.Hit;
            var sprite = view.CharacterSprite;
            var tween = Start(sprite);
            var direction = (view.Position - context.Board.GetCellCenter(cast.Actor.Position)).Normalized();
            var original = sprite.SelfModulate;
            sprite.SelfModulate = original.Lightened(hit.Flash) * (1 + hit.Flash);
            tween.TweenProperty(sprite, "position", sprite.Position + direction * hit.Recoil, hit.Seconds * .3);
            tween.Parallel().TweenProperty(sprite, "self_modulate", original, hit.Seconds * .3);
            tween.TweenProperty(sprite, "position", sprite.Position, hit.Seconds * .7);
        }
        return Task.CompletedTask;
    }

    public void Dispose()
    {
        if (_style != null) _style.EnabledChanged -= OnEnabled;
        OnEnabled(false);
    }
}
