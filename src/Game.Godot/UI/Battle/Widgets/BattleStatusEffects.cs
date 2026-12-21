using Game.Application;
using Game.Core.Definitions;
using Game.Godot.Resources;
using Game.Presentation.Battle;
using Godot;

namespace Game.Godot.UI.Battle;

// Visuals are owned by one combatant. No timer or animation can change the battle state.
internal sealed class BattleStatusEffects(BattleUnitView unit, Node2D animationSlot, Label nameLabel)
{
	private readonly float _nameLeft = nameLabel.OffsetLeft;
	private CpuParticles2D? _particles;
	private Sprite2D? _aura;
	private Sprite2D? _shield;
	private Sprite2D? _marker;
	private Node2D? _custom;
	private Sprite2D? _pulse;
	private BattleTriggerChange? _activePulse;
	private Tween? _pulseTween;
	private Tween? _periodic;

	public void Apply(BattleAppearance? previous, BattleAppearance? current)
	{
		if (previous?.Particles != current?.Particles) SetParticles(current?.Particles);
		if (previous?.Aura != current?.Aura) SetAura(current?.Aura);
		if (previous?.Shield != current?.Shield) SetShield(current?.Shield);
		if (previous?.Marker != current?.Marker) SetMarker(current?.Marker);
		if (previous?.Scene != current?.Scene) SetScene(current?.Scene);

		if (previous?.Periodic != current?.Periodic)
		{
			_periodic?.Kill();
			_periodic = null;
			if (current?.Periodic is { Trigger.Interval: { } interval } source)
			{
				_periodic = unit.CreateTween().SetLoops();
				_periodic.TweenInterval(interval);
				_periodic.TweenCallback(Callable.From(() =>
				{
					if (_pulse is null) PlayPulse(source, exiting: false);
				}));
			}
		}

		if (BattleAppearance.Transition(previous, current) is { } change)
		{
			PlayPulse(change.Source, change.Exiting);
		}
		else if (_activePulse is { } active)
		{
			// A rapid removal/reapplication may reverse a pulse even when its opposite is disabled.
			var stillPresent = current?.Triggers?.Contains(active.Source) == true;
			if (active.Exiting ? stillPresent : !stillPresent) StopPulse();
		}
	}

	public void Clear()
	{
		_periodic?.Kill();
		_periodic = null;
		StopPulse();
		Remove(ref _aura);
		Remove(ref _shield);
		SetMarker(null);
		Remove(ref _custom);
		Remove(ref _particles);
	}

	private static void Remove<T>(ref T? node) where T : Node2D
	{
		if (GodotObject.IsInstanceValid(node))
		{
			node!.Hide();
			node.QueueFree();
		}
		node = null;
	}

	private static Color ResolveColor(string name) =>
		new(BattleVisualColors.Palette[BattleVisualColors.Normalize(name)]);

	private Sprite2D Ring(string name, string color, float opacity, int mode)
	{
		var ring = unit.StatusRingScene.Instantiate<Sprite2D>();
		ring.Name = name;
		var material = (ShaderMaterial)ring.Material;
		material.SetShaderParameter("tint", new Color(ResolveColor(color), opacity));
		material.SetShaderParameter("mode", mode);
		material.SetShaderParameter("progress", 0f);
		unit.AddChild(ring);
		return ring;
	}

	private void SetShield(BattleShield? shield)
	{
		Remove(ref _shield);
		if (shield is null) return;
		_shield = unit.StatusShieldScene.Instantiate<Sprite2D>();
		_shield.Position = new Vector2(0, -87 * shield.Size);
		_shield.Scale = Vector2.One * shield.Size;
		var material = (ShaderMaterial)_shield.Material;
		material.SetShaderParameter("tint", new Color(ResolveColor(shield.Color), shield.Opacity));
		material.SetShaderParameter("progress", 0f);
		unit.AddChild(_shield);
		_shield.CreateTween().SetLoops().TweenProperty(material, "shader_parameter/progress", 1f, shield.Seconds)
			.From(0f);
	}

	private void SetAura(BattleAura? aura)
	{
		Remove(ref _aura);
		if (aura is null) return;
		_aura = Ring("StatusAura", aura.Color, aura.Opacity, 0);
		_aura.Position = new Vector2(0, -7);
		_aura.Scale = Vector2.One * aura.Size;
		_aura.CreateTween().SetLoops().TweenProperty(_aura.Material, "shader_parameter/progress", 1f, aura.Seconds)
			.From(0f);
	}

	private void PlayPulse(BattleTriggerSource source, bool exiting)
	{
		StopPulse();
		_activePulse = new(source, exiting);
		_pulse = Ring("StatusPulse", source.Trigger.Color, 1, exiting ? 2 : 1);
		var tween = _pulseTween = _pulse.CreateTween();
		tween.SetParallel();
		tween.TweenProperty(_pulse.Material, "shader_parameter/progress", 1f, source.Trigger.Seconds);
		tween.TweenProperty(_pulse, "position:y", exiting ? -7f : -128f, source.Trigger.Seconds)
			.From(exiting ? -128f : -7f);
		tween.Finished += StopPulse;
	}

	private void StopPulse()
	{
		_pulseTween?.Kill();
		_pulseTween = null;
		Remove(ref _pulse);
		_activePulse = null;
	}

	private void SetMarker(BattleMarker? marker)
	{
		Remove(ref _marker);
		nameLabel.OffsetLeft = _nameLeft;
		if (marker is null || AssetResolver.LoadTexture(marker.Icon) is not { } texture) return;
		nameLabel.OffsetLeft += 16;
		_marker = new Sprite2D
		{
			Name = "StatusMarker", Texture = texture, Position = new Vector2(-59, -194),
			Scale = Vector2.One * (22f / Math.Max(1, Math.Max(texture.GetWidth(), texture.GetHeight())))
		};
		unit.AddChild(_marker);
	}

	private void SetScene(BattleEffectScene? effect)
	{
		Remove(ref _custom);
		if (effect is null || AssetResolver.LoadBattleEffectScene(effect.Scene) is not { } packed) return;
		var instance = packed.Instantiate();
		if (instance is not Node2D node)
		{
			instance?.Free();
			Game.Logger.Warning($"Battle effect '{effect.Scene}' requires a Node2D root.");
			return;
		}
		node.Position += new Vector2(0, effect.Position switch { "头顶" => -170, "身体" => -82, _ => 0 });
		node.ZIndex = -1;
		unit.AddChild(node);
		_custom = node;
	}

	private void SetParticles(BattleParticles? effect)
	{
		Remove(ref _particles);
		if (effect is null) return;

		var emitter = unit.StatusParticlesScene.Instantiate<CpuParticles2D>();
		var (height, travel, width) = effect.Position switch
		{
			"头顶" => (90f, 18f, 20f),
			"脚底" => (3f, 30f, 38f),
			_ => (7f, 92f, 42f)
		};
		var (shape, lifetime) = effect.Preset switch
		{
			"气焰升腾" => (1, 0.85),
			"毒雾" => (2, 2.1),
			_ => (0, 1.65)
		};
		emitter.Position = new Vector2(0, -height);
		emitter.EmissionRectExtents = new Vector2(width, 3);
		emitter.Amount = effect.Density;
		emitter.Lifetime = lifetime;
		emitter.Preprocess = lifetime;
		emitter.SpeedScale = effect.Speed;
		emitter.InitialVelocityMin = (float)(travel / lifetime) * 0.78f;
		emitter.InitialVelocityMax = (float)(travel / lifetime) * 1.14f;
		emitter.ScaleAmountMin = effect.Size * 0.65f;
		emitter.ScaleAmountMax = effect.Size * 1.2f;
		var material = (ShaderMaterial)emitter.Material;
		material.SetShaderParameter("shape", shape);
		material.SetShaderParameter("tint", ResolveColor(effect.Color));
		material.SetShaderParameter("opacity", effect.Opacity);
		animationSlot.AddChild(emitter);
		emitter.Emitting = true;
		_particles = emitter;
	}
}
