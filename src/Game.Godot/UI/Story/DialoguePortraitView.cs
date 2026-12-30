using Game.Core.Definitions;
using Game.Godot.Resources;
using Godot;

namespace Game.Godot.UI.Story;

public sealed partial class DialoguePortraitView : Control
{
	private const string BreathingShaderPath = "res://assets/shader/standing_portrait_breathing.gdshader";
	private const float DefaultAnchorX = 285f;
	private const float DefaultAnchorY = 1038f;
	private const float TargetHeight = 820f;
	private const float MaxWidth = 560f;
	private const float EntranceSlidePixels = 24f;
	private const double EntranceDurationSeconds = 0.18d;

	private TextureRect _textureRect = null!;
	private Control _sceneHost = null!;
	private ShaderMaterial? _breathingMaterial;
	private AtlasTexture? _atlasTexture;
	private Node? _sceneInstance;
	private Tween? _entranceTween;
	private StandingPortraitSheetDefinition? _activeSheet;
	private string? _currentCacheKey;
	private double _sheetElapsed;
	private int _sheetFrameIndex = -1;
	private Vector2 _basePosition;

	public override void _Ready()
	{
		MouseFilter = MouseFilterEnum.Ignore;
		_textureRect = new TextureRect
		{
			Name = "PortraitTexture",
			MouseFilter = MouseFilterEnum.Ignore,
			ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
			StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
			TextureFilter = TextureFilterEnum.Linear,
		};
		AddChild(_textureRect);

		_sceneHost = new Control
		{
			Name = "PortraitSceneHost",
			MouseFilter = MouseFilterEnum.Ignore,
			MouseBehaviorRecursive = MouseBehaviorRecursiveEnum.Disabled,
		};
		AddChild(_sceneHost);

		if (ResourceLoader.Exists(BreathingShaderPath))
		{
			var shader = ResourceLoader.Load<Shader>(BreathingShaderPath);
			if (shader is not null)
			{
				_breathingMaterial = new ShaderMaterial { Shader = shader };
			}
		}

		SetProcess(false);
		Hide();
	}

	public override void _Process(double delta)
	{
		if (_activeSheet is null || _atlasTexture is null)
		{
			SetProcess(false);
			return;
		}

		var frameCount = _activeSheet.EffectiveFrameCount;
		if (frameCount <= 1)
		{
			SetProcess(false);
			return;
		}

		_sheetElapsed += delta;
		var rawIndex = (int)Math.Floor(_sheetElapsed * _activeSheet.Fps);
		var nextIndex = _activeSheet.Loop
			? rawIndex % frameCount
			: Math.Min(rawIndex, frameCount - 1);

		if (nextIndex != _sheetFrameIndex)
		{
			ApplySheetFrame(nextIndex);
		}

		if (!_activeSheet.Loop && nextIndex >= frameCount - 1)
		{
			SetProcess(false);
		}
	}

	public void ShowPortrait(ResolvedGodotStandingPortrait spec, bool instant = false)
	{
		ArgumentNullException.ThrowIfNull(spec);

		if (Visible && string.Equals(_currentCacheKey, spec.CacheKey, StringComparison.Ordinal))
		{
			if (instant)
			{
				SnapEntranceComplete();
			}
			return;
		}

		ClearVisuals();
		_currentCacheKey = spec.CacheKey;

		var anchor = new Vector2(DefaultAnchorX + spec.Offset.X, DefaultAnchorY + spec.Offset.Y);

		switch (spec.Kind)
		{
			case StandingPortraitKind.Scene:
				ShowScenePortrait(spec, anchor);
				break;
			case StandingPortraitKind.SpriteSheet:
				ShowSpriteSheetPortrait(spec, anchor);
				break;
			default:
				ShowTexturePortrait(spec, anchor);
				break;
		}

		_basePosition = Vector2.Zero;
		Show();
		if (instant)
		{
			SnapEntranceComplete();
		}
		else
		{
			PlayEntranceTransition();
		}
	}

	public void Clear()
	{
		KillEntranceTween();
		ClearVisuals();
		_currentCacheKey = null;
		Position = Vector2.Zero;
		Modulate = Colors.White;
		Hide();
	}

	public override void _ExitTree()
	{
		KillEntranceTween();
		ClearVisuals();
		_currentCacheKey = null;
	}

	private void ShowTexturePortrait(ResolvedGodotStandingPortrait spec, Vector2 anchor)
	{
		if (spec.Texture is null)
		{
			return;
		}

		_textureRect.Texture = spec.Texture;
		_textureRect.FlipH = spec.FlipX;
		_textureRect.Material = spec.Breathing ? _breathingMaterial : null;
		ApplyFittedRect(spec.Texture.GetSize(), spec.Scale, anchor);
		_textureRect.Show();
		_sceneHost.Hide();
	}

	private void ShowSpriteSheetPortrait(ResolvedGodotStandingPortrait spec, Vector2 anchor)
	{
		if (spec.Texture is null || spec.Sheet is null)
		{
			return;
		}

		_activeSheet = spec.Sheet;
		_sheetElapsed = 0d;
		_sheetFrameIndex = -1;

		var frameWidth = spec.Texture.GetWidth() / (float)spec.Sheet.Columns;
		var frameHeight = spec.Texture.GetHeight() / (float)spec.Sheet.Rows;

		_atlasTexture = new AtlasTexture
		{
			Atlas = spec.Texture,
			Region = new Rect2(0, 0, frameWidth, frameHeight),
			FilterClip = true,
		};

		_textureRect.Texture = _atlasTexture;
		_textureRect.FlipH = spec.FlipX;
		_textureRect.Material = spec.Breathing ? _breathingMaterial : null;
		ApplyFittedRect(new Vector2(frameWidth, frameHeight), spec.Scale, anchor);
		ApplySheetFrame(0);
		_textureRect.Show();
		_sceneHost.Hide();
		SetProcess(spec.Sheet.EffectiveFrameCount > 1);
	}

	private void ShowScenePortrait(ResolvedGodotStandingPortrait spec, Vector2 anchor)
	{
		if (spec.Scene is null)
		{
			return;
		}

		_textureRect.Hide();
		_sceneHost.Show();
		_sceneHost.Position = anchor;
		_sceneHost.Scale = new Vector2(spec.FlipX ? -spec.Scale : spec.Scale, spec.Scale);

		var instance = spec.Scene.Instantiate();
		_sceneInstance = instance;
		_sceneHost.AddChild(instance);
		TryPlaySceneAnimation(instance, spec.Expression);
	}

	private void ApplyFittedRect(Vector2 sourceSize, float scaleMultiplier, Vector2 anchor)
	{
		if (sourceSize.X <= 0f || sourceSize.Y <= 0f)
		{
			return;
		}

		var fitScale = Math.Min(TargetHeight / sourceSize.Y, MaxWidth / sourceSize.X) * scaleMultiplier;
		var renderSize = sourceSize * fitScale;
		_breathingMaterial?.SetShaderParameter("portrait_size", renderSize);
		_textureRect.Size = renderSize;
		_textureRect.Position = new Vector2(anchor.X - renderSize.X * 0.5f, anchor.Y - renderSize.Y);
	}

	private void ApplySheetFrame(int frameIndex)
	{
		if (_activeSheet is null || _atlasTexture is null || _atlasTexture.Atlas is null)
		{
			return;
		}

		_sheetFrameIndex = frameIndex;
		var column = frameIndex % _activeSheet.Columns;
		var row = frameIndex / _activeSheet.Columns;
		var frameWidth = _atlasTexture.Atlas.GetWidth() / (float)_activeSheet.Columns;
		var frameHeight = _atlasTexture.Atlas.GetHeight() / (float)_activeSheet.Rows;
		_atlasTexture.Region = new Rect2(column * frameWidth, row * frameHeight, frameWidth, frameHeight);
	}

	private static void TryPlaySceneAnimation(Node instance, string? expression)
	{
		var player = instance.FindChild("AnimationPlayer", recursive: true, owned: false) as AnimationPlayer
			?? FindFirstAnimationPlayer(instance);
		if (player is null)
		{
			return;
		}

		if (!string.IsNullOrWhiteSpace(expression) && player.HasAnimation(expression))
		{
			player.Play(expression);
			return;
		}

		if (player.HasAnimation("idle"))
		{
			player.Play("idle");
			return;
		}

		var list = player.GetAnimationList();
		if (list.Length > 0)
		{
			player.Play(list[0]);
		}
	}

	private static AnimationPlayer? FindFirstAnimationPlayer(Node root)
	{
		foreach (var child in root.GetChildren())
		{
			if (child is AnimationPlayer player)
			{
				return player;
			}

			var nested = FindFirstAnimationPlayer(child);
			if (nested is not null)
			{
				return nested;
			}
		}

		return null;
	}

	private void PlayEntranceTransition()
	{
		KillEntranceTween();
		Position = _basePosition + new Vector2(-EntranceSlidePixels, 0f);
		Modulate = new Color(1f, 1f, 1f, 0f);
		_entranceTween = CreateTween();
		_entranceTween.SetParallel(true);
		_entranceTween.SetTrans(Tween.TransitionType.Cubic);
		_entranceTween.SetEase(Tween.EaseType.Out);
		_entranceTween.TweenProperty(this, "position", _basePosition, EntranceDurationSeconds);
		_entranceTween.TweenProperty(this, "modulate:a", 1f, EntranceDurationSeconds);
	}

	private void SnapEntranceComplete()
	{
		KillEntranceTween();
		Position = _basePosition;
		Modulate = Colors.White;
	}

	private void KillEntranceTween()
	{
		if (_entranceTween is not null && GodotObject.IsInstanceValid(_entranceTween))
		{
			_entranceTween.Kill();
		}
		_entranceTween = null;
	}

	private void ClearVisuals()
	{
		SetProcess(false);
		_activeSheet = null;
		_sheetElapsed = 0d;
		_sheetFrameIndex = -1;
		_atlasTexture = null;

		if (_textureRect is not null)
		{
			_textureRect.Texture = null;
			_textureRect.Material = null;
			_textureRect.FlipH = false;
			_textureRect.Hide();
		}

		if (_sceneInstance is not null && GodotObject.IsInstanceValid(_sceneInstance))
		{
			_sceneHost.RemoveChild(_sceneInstance);
			_sceneInstance.QueueFree();
		}
		_sceneInstance = null;
		_sceneHost?.Hide();
	}
}
