using Game.Application;
using Game.Core.Definitions;
using Game.Godot.Resources;
using Godot;

namespace Game.Godot.UI;

public partial class MainMenu : Control
{
	private TextureButton _launcherButton = null!;
	private TextureButton _startButton = null!;
	private TextureButton _loadButton = null!;
	private TextureButton _musicButton = null!;
	private TextureRect _background = null!;
	private bool _isStarting;
	private bool _previousQuitOnGoBack;

	public override void _Ready()
	{
		if (!Game.IsInitialized)
		{
			throw new InvalidOperationException("Game runtime must be initialized by the mod launcher before opening main menu.");
		}

		_background = GetNode<TextureRect>("%Bg");
		_launcherButton = GetNode<TextureButton>("%LauncherButton");
		_startButton = GetNode<TextureButton>("%StartButton");
		_loadButton = GetNode<TextureButton>("%LoadButton");
		_musicButton = GetNode<TextureButton>("%MusicButton");

		if (Game.IsDesktopPlatform) _launcherButton.TooltipText = _launcherButton.AccessibilityName;
		_launcherButton.ButtonDown += () => _launcherButton.Scale = Vector2.One * 0.92f;
		_launcherButton.ButtonUp += () => _launcherButton.Scale = Vector2.One;
		_launcherButton.Pressed += ReturnToLauncher;
		_startButton.Pressed += OnStartPressed;
		_loadButton.Pressed += OnLoadPressed;
		_musicButton.Pressed += OnMusicPressed;

		_background.Texture = AssetResolver.LoadTexture(Game.Config.MainMenuBackground);
		UIRoot.Instance.SetHudSuppressed(true);
		Game.Audio.PlayBgm(Game.Config.MainMenuMusic);

		var tree = GetTree();
		_previousQuitOnGoBack = tree.QuitOnGoBack;
		tree.Root.GoBackRequested += OnGoBackRequested;
		VisibilityChanged += UpdateBackPolicy;
		UpdateBackPolicy();
	}

	public override void _ExitTree()
	{
		VisibilityChanged -= UpdateBackPolicy;
		GetTree().Root.GoBackRequested -= OnGoBackRequested;
		GetTree().QuitOnGoBack = _previousQuitOnGoBack;
	}

	private void UpdateBackPolicy() =>
		GetTree().QuitOnGoBack = !IsVisibleInTree() && _previousQuitOnGoBack;

	private void OnGoBackRequested()
	{
		if (!IsVisibleInTree() || _isStarting || UIRoot.Instance.TryHandlePanelBack()) return;
		ReturnToLauncher();
	}

	private void ReturnToLauncher()
	{
		if (_isStarting || !IsVisibleInTree()) return;
		_isStarting = true;
		SetButtonsDisabled(true);
		GameRuntimeBootstrap.ReturnToLauncher(GetTree());
	}

	private async void OnStartPressed()
	{
		if (_isStarting)
		{
			return;
		}

		_isStarting = true;
		SetButtonsDisabled(true);

		try
		{
			Hide();
			await GameFlow.StartNewGameAsync();
		}
		catch (Exception exception)
		{
			Show();
			Game.Logger.Error("Starting new game failed.", exception);
			UIRoot.Instance.ShowSuggestion(exception.Message);
		}
		finally
		{
			_isStarting = false;
			SetButtonsDisabled(false);
		}
	}

	private void OnLoadPressed()
	{
		UIRoot.Instance.ShowSaveSlotSelectionPanel(SaveSlotPanelMode.Load);
	}

	private async void OnMusicPressed()
	{
		_musicButton.Disabled = true;
		try
		{
			var tracks = BuildMusicChoices();
			var options = tracks.Select(FormatMusicChoice).ToArray();
			var selectedIndex = await UIRoot.Instance.ShowCancelableChoicesAsync(null, "音乐欣赏", options);
			if (selectedIndex is int index)
			{
				Game.Audio.PlayBgm(tracks[index].Id);
			}
		}
		catch (OperationCanceledException)
		{
			// The selection was interrupted by another presentation or scene exit.
		}
		finally
		{
			if (GodotObject.IsInstanceValid(_musicButton))
			{
				_musicButton.Disabled = false;
			}
		}
	}

	private IReadOnlyList<ResourceDefinition> BuildMusicChoices()
	{
		return Game.ContentRepository
			.GetResourcesByGroup("音乐")
			.Concat(Game.ContentRepository.GetResourcesByGroup("战斗音乐"))
			.ToList();
	}

	private static string FormatMusicChoice(ResourceDefinition resource) => resource.Id;

	private void SetButtonsDisabled(bool disabled)
	{
		_launcherButton.Disabled = disabled;
		_startButton.Disabled = disabled;
		_loadButton.Disabled = disabled;
		_musicButton.Disabled = disabled;
	}
}
