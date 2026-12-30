using Godot;

namespace Game.Godot.UI.Battle;

public partial class BattleFloatText : Node2D
{
	private const float RandomOffsetX = 50f;
	private const float FloatRiseDistance = 150f;
	private const float RandomRiseDistance = 50f;
	private const float PopupRiseDistance = 100f;
	private const int PopupFontSize = 30;

	private Label _label = null!;

	public override void _Ready()
	{
		_label = GetNode<Label>("%TextLabel");
	}

	public void Play(string text, Color color)
	{
		_label.Text = text;
		_label.Modulate = color;
		Scale = Vector2.One;

		var endPosition = Position + new Vector2(
			(float)GD.RandRange(-RandomOffsetX, RandomOffsetX),
			-(FloatRiseDistance + (float)GD.RandRange(0.0, RandomRiseDistance)));

		var tween = CreateTween();
		tween.TweenProperty(this, "position", endPosition, 1.5d)
			.SetTrans(Tween.TransitionType.Elastic)
			.SetEase(Tween.EaseType.Out);
		tween.Parallel()
			.TweenProperty(this, "scale", new Vector2(1.3f, 1.3f), 1.5d)
			.SetTrans(Tween.TransitionType.Expo)
			.SetEase(Tween.EaseType.Out);
		tween.Finished += QueueFree;
	}

	internal void PlayLegend(string name)
	{
		_label.Text = name;
		var settings = (LabelSettings)_label.LabelSettings.Duplicate();
		settings.OutlineSize = 6;
		_label.LabelSettings = settings;
		_label.Modulate = new Color("ffda76");
		Scale = Vector2.One * 1.35f;
		// Clamp in viewport space, then convert back to the moving unit's coordinates.
		var parent = GetParent<Node2D>().GetGlobalTransformWithCanvas();
		var bounds = GetViewportRect().Grow(-8);
		var font = settings.Font ?? _label.GetThemeFont("font");
		var width = font.GetStringSize(name, fontSize: settings.FontSize).X + 2 * settings.OutlineSize;
		var half = Math.Min(bounds.Size.X * .5f, width * parent.X.Length() * Scale.X * .5f);
		var center = parent * Position;
		center.X = Mathf.Clamp(center.X, bounds.Position.X + half, bounds.End.X - half);
		center.Y = Math.Max(center.Y, bounds.Position.Y + 55 * parent.Y.Length());
		Position = parent.AffineInverse() * center;
		var tween = CreateTween();
		tween.TweenProperty(this, "position:y", Position.Y - 30, .65).SetTrans(Tween.TransitionType.Quad).SetEase(Tween.EaseType.Out);
		tween.Parallel().TweenProperty(this, "modulate:a", 0f, .22).SetDelay(.43);
		tween.Finished += QueueFree;
	}

	public void PlayPopup(string text, Color color)
	{
		_label.Text = text;
		_label.Modulate = color;
		Scale = Vector2.One;
		_label.AddThemeFontSizeOverride("font_size", PopupFontSize);

		var tween = CreateTween();
		tween.TweenProperty(this, "position:y", Position.Y - PopupRiseDistance, 2d);
		tween.Finished += QueueFree;
	}
}
