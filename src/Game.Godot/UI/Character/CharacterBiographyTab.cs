using Game.Application.Formatters;
using Game.Core.Model.Character;
using Godot;

namespace Game.Godot.UI;

public partial class CharacterBiographyTab : Control
{
	private RichTextLabel _biographyLabel = null!;

	public override void _Ready()
	{
		_biographyLabel = GetNode<RichTextLabel>("%BiographyLabel");
	}

	public void Setup(CharacterInstance character)
	{
		ArgumentNullException.ThrowIfNull(character);
		var text = CharacterBiographyFormatter.FormatCn(character, Game.ContentRepository, Game.State.Journal);
		if (_biographyLabel.Text == text) return;
		_biographyLabel.Text = text;
		_biographyLabel.ScrollToLine(0);
	}
}
