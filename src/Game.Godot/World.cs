using Game.Application;
using Game.Godot.Resources;
using Game.Godot.Map;
using Game.Godot.Persistence;
using Game.Godot.UI;
using Godot;

namespace Game.Godot;

public partial class World : Control
{
	public static World Instance { get; private set; } = null!;
	
	[Export]
	public PackedScene MapScreenScene { get; set; } = null!;

	private TextureRect _background = null!;
	private int _backgroundVersion;
	private int _mapVersion;

	public Control? CurrentScene { get; private set; }

	public AutoSaveCoordinator AutoSave { get; private set; } = null!;
	public PlayTimeCoordinator PlayTime { get; private set; } = null!;
	public ProfilePersistenceCoordinator Persistence { get; private set; } = null!;

	public override void _Ready()
	{
		_background = GetNode<TextureRect>("%Background");
		AutoSave = GetNode<AutoSaveCoordinator>("%AutoSaveCoordinator");
		PlayTime = GetNode<PlayTimeCoordinator>("%PlayTimeCoordinator");
		Instance = this;
		Persistence = new ProfilePersistenceCoordinator();
		AddChild(Persistence);
	}

	public Task EnterMapAsync(string mapId, string? locationId = null, CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested();
		var result = locationId is null ? Game.MapService.EnterMap(mapId) : Game.MapService.EnterMap(mapId, locationId);
		return ShowMapAsync(result, cancellationToken);
	}

	public void ShowStoryAnimation(string animationId)
	{
		if (string.IsNullOrWhiteSpace(animationId))
		{
			throw new ArgumentException("Animation id cannot be empty.", nameof(animationId));
		}

		Game.Logger.Info($"Story animation requested: {animationId}");
	}

	public async Task SetBackgroundAsync(string? resourceId, CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested();
		var version = ++_backgroundVersion;
		var state = Game.State;
		var texture = await AssetResolver.PrepareBackgroundAsync(resourceId).WaitAsync(cancellationToken);
		if (version != _backgroundVersion || !IsCurrent(state)) throw new OperationCanceledException();
		ApplyBackground(texture);
	}

	private bool IsCurrent(global::Game.Core.Model.GameState state) =>
		IsInstanceValid(this) && IsInsideTree() && !IsQueuedForDeletion() && ReferenceEquals(this, Instance) &&
		Game.IsInitialized && ReferenceEquals(state, Game.State) && !Game.Session.Execution.IsTerminal;

	private void ApplyBackground(Texture2D? background)
	{
		_background.Texture = background;
		_background.Visible = background is not null;
	}

	private async Task ShowMapAsync(MapEnterResult result, CancellationToken cancellationToken)
	{
		var version = ++_mapVersion;
		var backgroundVersion = ++_backgroundVersion;
		var state = Game.State;
		bool Current() => version == _mapVersion && !cancellationToken.IsCancellationRequested && IsCurrent(state);

		// Keep the previous backdrop, but never accept input on the old map.
		CurrentScene?.QueueFree();
		CurrentScene = null;
		var background = AssetResolver.PrepareBackgroundAsync(result.Map.Picture);
		await Task.WhenAll(background, MapEntityPresentation.PrepareAsync(result, Current)).WaitAsync(cancellationToken);
		if (!Current()) throw new OperationCanceledException(cancellationToken);
		var texture = await background;
		if (backgroundVersion == _backgroundVersion) ApplyBackground(texture);
		var instance = MapScreenScene.Instantiate();
		if (instance is not MapScreen mapScreen)
		{
			instance.QueueFree();
			throw new InvalidOperationException("Map screen scene root must be MapScreen.");
		}

		try
		{
			mapScreen.Hide();
			AddChild(mapScreen);
			await mapScreen.InitializeAsync(result, texture, Current);
			if (!Current()) throw new OperationCanceledException(cancellationToken);
			mapScreen.SetStoryPresentationActive(UIRoot.Instance.IsStoryPresentationActive);
			CurrentScene = mapScreen;
			mapScreen.Show();
		}
		finally
		{
			if (CurrentScene != mapScreen && IsInstanceValid(mapScreen)) mapScreen.QueueFree();
		}
	}

	public void RefreshCurrentMap()
	{
		var result = Game.MapService.GetCurrentMap();
		if (CurrentScene is MapScreen mapScreen && mapScreen.MapId == result.Map.Id)
		{
			_backgroundVersion++;
			ApplyBackground(mapScreen.Background);
			mapScreen.Refresh(result);
			return;
		}

		_ = RestoreMapAsync(result);
	}

	public void RestoreCurrentMap() => _ = RestoreMapAsync(Game.MapService.GetCurrentMap());

	private async Task RestoreMapAsync(MapEnterResult result)
	{
		try { await ShowMapAsync(result, CancellationToken.None); }
		catch (OperationCanceledException) { }
		catch (Exception error) { Game.Logger.Error($"Cannot restore map '{result.Map.Id}'.", error); }
	}
}
