using Game.Application;
using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Presentation.Battle;
using Godot;

namespace Game.Godot.UI.Battle;

public partial class BattleUnitView : Node2D
{
	private static readonly StringName LibraryKey = new(string.Empty);

	private static readonly Color PlayerBarColor = new(0.78f, 0.18f, 0.18f, 1f);
	private static readonly Color EnemyBarColor = new(0.6f, 0.12f, 0.12f, 1f);
	private static readonly Color ManaBarColor = new(0.2f, 0.48f, 0.9f, 1f);
	private static readonly Color GaugeBarColor = new(0.95f, 0.95f, 0.95f, 1f);
	private static readonly Color RagePipColor = new(1f, 0.78f, 0.1f, 1f);
	private static readonly Color EnemyNameColor = Colors.Red;

	private Sprite2D _sprite = null!;
	[Export] public ShaderMaterial AfterimageMaterial { get; set; } = null!;
	[Export] public Shader BodyShader { get; set; } = null!;
	[Export] public PackedScene StatusParticlesScene { get; set; } = null!;
	[Export] public PackedScene StatusRingScene { get; set; } = null!;
	[Export] public PackedScene StatusShieldScene { get; set; } = null!;
	private BattleStatusEffects? _status;
	private Node2D? _triggerLayer;
	private BattleAppearance? _appearance;
	private ShaderMaterial? _bodyMaterial;
	private Material? _originalMaterial;
	private Tween? _glowTween;
	private double _glowPeriod;
	private readonly record struct Pose(double Time, Transform2D Transform, Texture2D Texture, Vector2 Offset);
	private readonly List<Pose> _history = [];
	private Sprite2D[] _afterimages = [];
	private double _elapsed;
	private double _spacing;
	private Node2D _animationSlot = null!;
	private Tween? _motion;
	private Vector2 _restPosition;
	private Color _restColor;
	private Sprite2D _activeArrow = null!;
	private AnimationPlayer _animationPlayer = null!;
	private AnimationTree _animationTree = null!;
	private AnimationNodeStateMachinePlayback _stateMachine = null!;
	private AnimationLibrary? _animationLibrary;
	private Control _tooltipHitArea = null!;
	private Label _nameLabel = null!;
	private RichTextLabel _buffListLabel = null!;
	private ProgressBar _hpBar = null!;
	private ProgressBar _mpBar = null!;
	private ProgressBar _gaugeBar = null!;
	private VBoxContainer _ragePips = null!;
	private Control _speechBubble = null!;
	private TextureRect _speechHead = null!;
	private Label _speechLabel = null!;
	private Texture2D? _portraitTexture;
	private ulong _speechSerial;

	public string UnitId { get; private set; } = string.Empty;

	public override void _Ready()
	{
		SetProcess(false);
		_sprite = GetNode<Sprite2D>("%Sprite");
		_animationSlot = GetNode<Node2D>("%AnimationSlot");
		_activeArrow = GetNode<Sprite2D>("%ActiveArrow");
		_animationPlayer = GetNode<AnimationPlayer>("%AnimationPlayer");
		_animationTree = GetNode<AnimationTree>("%AnimationTree");
		_stateMachine = _animationTree.Get("parameters/playback").As<AnimationNodeStateMachinePlayback>();
		_tooltipHitArea = GetNode<Control>("%TooltipHitArea");
		_nameLabel = GetNode<Label>("%NameLabel");
		_buffListLabel = GetNode<RichTextLabel>("%BuffListLabel");
		_hpBar = GetNode<ProgressBar>("%HpBar");
		_mpBar = GetNode<ProgressBar>("%MpBar");
		_gaugeBar = GetNode<ProgressBar>("%GaugeBar");
		_ragePips = GetNode<VBoxContainer>("%RagePips");
		_speechBubble = GetNode<Control>("%SpeechBubble");
		_speechHead = GetNode<TextureRect>("%SpeechHead");
		_speechLabel = GetNode<Label>("%SpeechLabel");
		_animationTree.Active = false;
	}

	public void Configure(BattleBoardUnitVisual unit)
	{
		ArgumentNullException.ThrowIfNull(unit);

		if (!unit.IsAlive || UnitId != unit.UnitId) StopMotion();
		UnitId = unit.UnitId;
		SetAnimationSet(unit.AnimationLibrary);
		ApplyAppearance(unit.Appearance, unit.IsAlive && unit.EnhancedPresentation);
		SetFacing(unit.Facing);
		_portraitTexture = unit.PortraitTexture;

		_nameLabel.Text = unit.Name;
		_nameLabel.SelfModulate = unit.IsPlayerUnit ? Colors.White : EnemyNameColor;
		UpdateBar(_hpBar, unit.Hp, unit.MaxHp, unit.IsPlayerUnit ? PlayerBarColor : EnemyBarColor);
		UpdateBar(_mpBar, unit.Mp, unit.MaxMp, ManaBarColor);
		UpdateBar(_gaugeBar, unit.ActionGauge, 100, GaugeBarColor);
		UpdateRagePips(unit.Rage);
		UpdateBuffList(unit.Buffs);
		_tooltipHitArea.TooltipText = $"生命 {unit.Hp}/{unit.MaxHp}\n内力 {unit.Mp}/{unit.MaxMp}\n怒气 {unit.Rage}/{BattleUnit.MaxRage}";
		_activeArrow.Visible = unit.IsActing;
		Visible = unit.IsAlive;
		Modulate = Colors.White;
	}

	public void PlayTriggerAnimation(PackedScene scene, AnimationLibrary library, float size, float speed)
	{
		if (!library.HasAnimation("default") || library.GetAnimation("default").LoopMode != Animation.LoopModeEnum.None)
		{
			Game.Logger.Warning($"Trigger animation '{library.ResourcePath}' requires a non-looping default clip.");
			return;
		}
		if (_triggerLayer is null)
		{
			_triggerLayer = new Node2D { Name = "TriggerAnimations" };
			AddChild(_triggerLayer);
		}
		var effect = scene.Instantiate<BattleSkillView>();
		effect.Scale = Vector2.One * size;
		_triggerLayer.AddChild(effect);
		effect.PlayOnce(library, speed);
	}

	private void ClearTriggerAnimations()
	{
		if (_triggerLayer is null) return;
		_triggerLayer.Hide();
		_triggerLayer.QueueFree();
		_triggerLayer = null;
	}

	private void ApplyAppearance(BattleAppearance? appearance, bool enabled)
	{
		if (!enabled)
		{
			ClearTriggerAnimations();
			_status?.Clear();
			_status = null;
		}
		if (_appearance == appearance) return;
		if (enabled)
		{
			_status ??= new BattleStatusEffects(this, _animationSlot, _nameLabel);
			_status.Apply(_appearance, appearance);
		}
		var previous = _appearance;
		_appearance = appearance;
		if (previous?.Tint == appearance?.Tint && previous?.Glow == appearance?.Glow &&
			previous?.Transparency == appearance?.Transparency) return;
		if (appearance is null or { Tint: null, Transparency: null, Glow: null })
		{
			ClearBodyEffect();
			return;
		}

		static Color LayerColor(string? name, float strength) => name is null
			? Colors.Transparent
			: new Color(new Color(BattleVisualColors.Palette[BattleVisualColors.Normalize(name)]), strength);

		var tint = appearance.Tint;
		var glow = appearance.Glow;
		SetBodyEffect(LayerColor(tint?.Color, tint?.Strength ?? 0), appearance.Transparency?.Opacity ?? 1,
			LayerColor(glow?.Color, glow?.Strength ?? 0), glow?.Seconds ?? 0);
	}

	// Only the sprite uses this material. The parent still controls attack motion and hit flashes.
	public void SetBodyEffect(Color tint, float opacity, Color glow, double seconds)
	{
		if (_bodyMaterial is null)
		{
			_originalMaterial = _sprite.Material;
			_bodyMaterial = new ShaderMaterial { Shader = BodyShader };
			_sprite.Material = _bodyMaterial;
		}
		_bodyMaterial.SetShaderParameter("body_tint", tint);
		_bodyMaterial.SetShaderParameter("opacity", opacity);
		_bodyMaterial.SetShaderParameter("glow", glow);
		// A change of tint or opacity must not restart an ongoing breathing cycle.
		if (_glowTween is not null && _glowPeriod == seconds) return;
		_glowPeriod = seconds;
		_glowTween?.Kill();
		_glowTween = null;
		_bodyMaterial.SetShaderParameter("pulse", 0f);
		if (seconds <= 0) return;
		_glowTween = CreateTween().SetLoops().SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.InOut);
		_glowTween.TweenProperty(_bodyMaterial, "shader_parameter/pulse", 1f, seconds / 2);
		_glowTween.TweenProperty(_bodyMaterial, "shader_parameter/pulse", 0f, seconds / 2);
	}

	public void ClearBodyEffect()
	{
		if (_bodyMaterial is null) return;
		_glowTween?.Kill();
		_glowTween = null;
		_sprite.Material = _originalMaterial;
		_originalMaterial = null;
		_bodyMaterial = null;
	}

	public async void ShowSpeech(string text)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(text);

		var serial = ++_speechSerial;
		_speechLabel.Text = text;
		_speechHead.Texture = _portraitTexture;
		_speechBubble.Visible = true;

		await ToSignal(GetTree().CreateTimer(2d), SceneTreeTimer.SignalName.Timeout);
		if (serial == _speechSerial && GodotObject.IsInstanceValid(this))
		{
			_speechBubble.Visible = false;
		}
	}

	public void PlayIdle()
	{
		StopAfterimages();
		TravelAnimation("idle");
	}

	public void PlayMoveLoop()
	{
		StopMotion();
		TravelAnimation("move");
	}

	// Sample only the artwork. Each echo follows the same path with a fixed delay in game time.
	public void StartAfterimages(int count, double seconds, float opacity, Color tint)
	{
		StopAfterimages();
		if (count <= 0 || seconds <= 0) return;
		_elapsed = 0;
		_spacing = seconds / count;
		_afterimages = new Sprite2D[count];
		for (var i = count - 1; i >= 0; i--)
		{
			var echo = new Sprite2D
			{
				Name = $"Afterimage{i + 1}", Visible = false, ZIndex = -1,
				Centered = _sprite.Centered, TextureFilter = _animationSlot.TextureFilter,
				Material = tint.A == 0 ? null : AfterimageMaterial,
				SelfModulate = new Color(tint.A == 0 ? Colors.White : tint,
					opacity * (_appearance?.Transparency?.Opacity ?? 1) * (count - i) / count)
			};
			AddChild(echo);
			_afterimages[i] = echo;
		}
		SetProcess(true);
	}

	public void ResetAfterimages()
	{
		_history.Clear();
		foreach (var echo in _afterimages) echo.Hide();
	}

	public void FadeAfterimages(double seconds)
	{
		foreach (var echo in _afterimages)
			echo.CreateTween().TweenProperty(echo, "modulate:a", 0f, seconds)
				.SetTrans(Tween.TransitionType.Quad).SetEase(Tween.EaseType.In);
	}

	public override void _Process(double delta)
	{
		if (_afterimages.Length == 0 || delta <= 0 || _sprite.Texture is not { } texture) return;
		_elapsed += delta;
		_history.Add(new Pose(_elapsed, Transform * _animationSlot.Transform * _sprite.Transform, texture, _sprite.Offset));
		var index = _history.Count - 1;
		if (index == 0) return;
		// Let the trail grow from the starting point, even for a single short step.
		var spacing = Math.Min(_spacing, (_elapsed - _history[0].Time) / _afterimages.Length);
		var toLocal = Transform.AffineInverse();
		for (var i = 0; i < _afterimages.Length; i++)
		{
			var time = Math.Max(_history[0].Time, _elapsed - (i + 1) * spacing);
			while (index > 0 && _history[index].Time > time) index--;
			var pose = _history[index];
			var next = _history[index + 1];
			var weight = (float)((time - pose.Time) / (next.Time - pose.Time));
			var transform = pose.Transform;
			transform.Origin = transform.Origin.Lerp(next.Transform.Origin, weight);
			var echo = _afterimages[i];
			echo.Transform = toLocal * transform;
			echo.Texture = pose.Texture;
			echo.Offset = pose.Offset;
			echo.Visible = true;
		}
		// Retain only the two bounding samples around the oldest echo and everything newer.
		if (index > 0) _history.RemoveRange(0, index);
	}

	private void StopAfterimages()
	{
		if (_afterimages.Length == 0) return;
		SetProcess(false);
		foreach (var echo in _afterimages)
		{
			echo.Hide();
			echo.QueueFree();
		}
		_afterimages = [];
		_history.Clear();
	}

	public void PlayAttack(Action? completed = null)
	{
		StopMotion();
		TravelAnimation("attack");
		completed?.Invoke();
	}

	public void PlayHit(Action? completed = null)
	{
		StopMotion();
		TravelAnimation("hit");
		completed?.Invoke();
	}

	// Only move the artwork. The board owns the unit anchor, and the model owns Sprite tracks.
	public void AnimateAttack(Vector2 direction, float windup, float lunge, double impactDelay)
	{
		StopMotion();
		if (direction.IsZeroApprox() || (windup == 0 && lunge == 0)) return;
		var tween = BeginMotion();
		tween.TweenProperty(_animationSlot, "position", _restPosition - direction * windup, impactDelay * 0.78)
			.SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.InOut);
		tween.TweenProperty(_animationSlot, "position", _restPosition + direction * lunge, impactDelay * 0.22)
			.SetTrans(Tween.TransitionType.Quad).SetEase(Tween.EaseType.In);
		tween.TweenProperty(_animationSlot, "position", _restPosition, 0.18)
			.SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.Out);
	}

	public void AnimateHit(Vector2 direction, float recoil, float flash, double seconds)
	{
		StopMotion();
		if (recoil == 0 && flash == 0) return;
		var tween = BeginMotion();
		_animationSlot.Modulate = _restColor * new Color(1 + flash, 1 + flash, 1 + flash, 1);
		tween.TweenProperty(_animationSlot, "position", _restPosition + direction * recoil, seconds * 0.28)
			.SetTrans(Tween.TransitionType.Quad).SetEase(Tween.EaseType.Out);
		tween.Parallel().TweenProperty(_animationSlot, "modulate", _restColor, seconds * 0.28);
		tween.TweenProperty(_animationSlot, "position", _restPosition, seconds * 0.72)
			.SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
	}

	private Tween BeginMotion()
	{
		_restPosition = _animationSlot.Position;
		_restColor = _animationSlot.Modulate;
		_motion = CreateTween();
		_motion.Finished += () => _motion = null;
		return _motion;
	}

	private void StopMotion()
	{
		StopAfterimages();
		if (_motion is null) return;
		_motion.Kill();
		_motion = null;
		_animationSlot.Position = _restPosition;
		_animationSlot.Modulate = _restColor;
	}

	public override void _ExitTree()
	{
		StopMotion();
		ClearTriggerAnimations();
		_appearance = null;
		_status?.Clear();
		_status = null;
		ClearBodyEffect();
	}

	public void ApplyFacing(BattleFacing facing)
	{
		SetFacing(facing);
	}

	private void SetAnimationSet(AnimationLibrary? animationLibrary)
	{
		if (ReferenceEquals(_animationLibrary, animationLibrary) ||
			(_animationLibrary is not null &&
				animationLibrary is not null &&
				_animationLibrary.ResourcePath == animationLibrary.ResourcePath))
		{
			return;
		}

		StopMotion();
		if (_animationPlayer.HasAnimationLibrary(LibraryKey))
		{
			_animationPlayer.RemoveAnimationLibrary(LibraryKey);
		}

		_animationLibrary = animationLibrary;
		if (animationLibrary is not null)
		{
			_animationPlayer.AddAnimationLibrary(LibraryKey, animationLibrary);
		}

		_animationTree.Active = animationLibrary is not null;
		PlayIdle();
	}

	private void SetFacing(BattleFacing facing)
	{
		_sprite.Scale = new Vector2(facing == BattleFacing.Right ? 1f : -1f, 1f);
	}

	private void TravelAnimation(string animationName)
	{
		var stateName = new StringName(animationName);
		if (!_animationTree.Active || !_animationPlayer.HasAnimation(stateName))
		{
			return;
		}

		_stateMachine.Travel(stateName);
	}

	private static void UpdateBar(ProgressBar bar, int current, int max, Color color)
	{
		bar.MaxValue = Math.Max(max, 1);
		bar.Value = Mathf.Clamp(current, 0, Math.Max(max, 1));
		bar.Modulate = color;
	}

	private void UpdateRagePips(int rage)
	{
		var currentRage = Math.Clamp(rage, 0, BattleUnit.MaxRage);
		for (var index = 0; index < _ragePips.GetChildCount(); index++)
		{
			if (_ragePips.GetChild(index) is not ColorRect pip)
			{
				continue;
			}

			pip.Visible = index < currentRage;
			pip.Color = RagePipColor;
		}
	}

	private void UpdateBuffList(IReadOnlyList<BattleBoardBuffVisual> buffs)
	{
		if (buffs.Count == 0)
		{
			_buffListLabel.Text = string.Empty;
			_buffListLabel.Visible = false;
			return;
		}

		_buffListLabel.Text = string.Join('\n', buffs.Select(FormatBuffLine));
		_buffListLabel.Visible = true;
	}

	private static string FormatBuffLine(BattleBoardBuffVisual buff)
	{
		var levelText = buff.Level == 0 ? string.Empty : buff.Level.ToString();
		var turnsText = buff.RemainingTurns.ToString();
		var color = buff.IsDebuff ? "red" : "yellow";
		return $"[color={color}]{buff.Name}{levelText} {turnsText}[/color]";
	}
}
