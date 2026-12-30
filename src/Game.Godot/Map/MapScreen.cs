using Game.Application;
using Game.Godot.UI;
using Game.Core.Definitions;
using Game.Core.Story;
using Game.Godot.Resources;
using Godot;

namespace Game.Godot.Map;

public partial class MapScreen : Control
{
	private bool _isHandlingInteraction;

	[Export]
	public PackedScene MapEntityBoxScene { get; set; } = null!;

	private Control _mapBigTab = null!;
	private Control _mapSmallTab = null!;
	private Control _cameraButton = null!;
	private TextureRect _smallMapBackground = null!;
	private ColorRect _smallMapTimeDim = null!;
	private HBoxContainer _mapEntityList = null!;
	private ScrollContainer _smallMapLocationScroll = null!;
	private MapLocationTooltipLayer _locationTooltipLayer = null!;
	private Control _bottomBox = null!;
	private RichTextLabel _mapDescriptionLabel = null!;
	private IDisposable? _clockChangedSubscription;
	private IDisposable? _questSubscription;
	private IDisposable? _fieldSubscription;
	private MapEnterResult? _displayed;
	private bool _isStoryPresentationActive;

	public override void _Ready()
	{
		_mapBigTab = GetNode<Control>("%MapBigTab");
		_mapSmallTab = GetNode<Control>("%MapSmallTab");
		_locationTooltipLayer = GetNode<MapLocationTooltipLayer>("%TooltipHost");
		_locationTooltipLayer.LocationActivated += OnLocationPressed;
		InitializeLargeMapNodes();
		_smallMapBackground = GetNode<TextureRect>("%SmallMapBackground");
		_smallMapTimeDim = GetNode<ColorRect>("%SmallMapTimeDim");
		_cameraButton = GetNode<Control>("%CameraButton");
		_smallMapLocationScroll = GetNode<ScrollContainer>("%SmallMapLocationScroll");
		_mapEntityList = GetNode<HBoxContainer>("%MapEntityList");
		_bottomBox = GetNode<Control>("%BottomBox");
		_mapDescriptionLabel = GetNode<RichTextLabel>("%MapDescriptionLabel");
		_clockChangedSubscription = Game.Session.Events.Subscribe<ClockChangedEvent>(OnClockChanged);
		_questSubscription = Game.Session.Events.Subscribe<QuestBookChangedEvent>(_ =>
		{
			RefreshConditionalLocations();
			foreach (var button in _mapEntityList.GetChildren().OfType<MapEntityButton>())
				button.RefreshQuestMarker();
			_largeMapView.RefreshQuestMarkers();
		});
		_smallMapLocationScroll.ScrollStarted += _locationTooltipLayer.Dismiss;
		_fieldSubscription = Game.Session.Events.Subscribe<ModFieldsChangedEvent>(_ => RefreshConditionalLocations());
	}

	private void RefreshConditionalLocations()
	{
		if (_displayed is not { } current || _isHandlingInteraction) return;
		var session = Game.Session;
		var state = session.State;
		Callable.From(() =>
		{
			if (!IsInstanceValid(this) || !IsInsideTree() || !ReferenceEquals(current, _displayed) ||
				!ReferenceEquals(session, Game.Session) || !ReferenceEquals(state, session.State)) return;
			var next = session.MapService.RefreshFieldLocations(current);
			if (!ReferenceEquals(next, current)) Apply(next);
		}).CallDeferred();
	}

	public override void _ExitTree()
	{
		_locationTooltipLayer.Dismiss();
		_clockChangedSubscription?.Dispose();
		_questSubscription?.Dispose();
		_fieldSubscription?.Dispose();
		_questSubscription = null;
		_fieldSubscription = null;
		_clockChangedSubscription = null;
	}

	private void OnClockChanged(ClockChangedEvent _)
	{
		if (_mapBigTab.Visible)
		{
			ApplyLargeMapTimeLighting();
			return;
		}

		if (_mapSmallTab.Visible)
		{
			ApplySmallMapTimeLighting();
		}
	}

	public void SetStoryPresentationActive(bool active)
	{
		_isStoryPresentationActive = active;
		ApplyStoryPresentationVisibility();
	}

	internal string? MapId => _displayed?.Map.Id;
	internal Texture2D? Background { get; private set; }

	internal async Task InitializeAsync(MapEnterResult result, Texture2D? background, Func<bool> current)
	{
		Background = background;
		var large = result.Map.Kind == MapKind.Large;
		if (large)
		{
			// Marker nodes must enter the tree on the main thread. Keep the new
			// screen hidden while spreading that work across frames.
			const ulong budgetUsec = 10000;
			var tree = GetTree();
			var start = Time.GetTicksUsec();
			foreach (var location in result.Locations)
			{
				if (Time.GetTicksUsec() - start >= budgetUsec)
				{
					await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
					if (!current() || !IsInstanceValid(this) || !IsInsideTree())
						throw new OperationCanceledException();
					start = Time.GetTicksUsec();
				}
				_largeMapView.AddMarker(location);
			}
		}
		Game.Audio.PlayBgm(result.Map.Musics);
		Apply(result, markersPrepared: large);
	}

	public bool IsHandlingInteraction => _isHandlingInteraction;

	public void Refresh(MapEnterResult result) => Apply(result);

	private void Apply(MapEnterResult result, bool markersPrepared = false)
	{
		_displayed = result;
		_locationTooltipLayer.Dismiss();
		_mapDescriptionLabel.Text = result.Map.Description ?? "";

		if (result.Map.Kind == MapKind.Large)
		{
			_mapBigTab.Show();
			_mapSmallTab.Hide();
			FillLargeMap(result, markersPrepared);
		}
		else
		{
			_mapBigTab.Hide();
			_mapSmallTab.Show();
			FillSmallMap(result);
		}

		ApplyStoryPresentationVisibility();
	}

	private void FillSmallMap(MapEnterResult result)
	{
		SetSmallMapBackground(Background);
		ClearChildren(_mapEntityList);

		foreach (var location in result.Locations)
		{
			_mapEntityList.AddChild(CreateEntityButton(MapEntityBoxScene, location));
		}
	}

	private MapEntityButton CreateEntityButton(
		PackedScene scene,
		(string MapId, MapLocationDefinition Location, MapEventDefinition? Event) location)
	{
		var instance = scene.Instantiate();
		if (instance is not MapEntityButton button)
		{
			instance.QueueFree();
			throw new InvalidOperationException("Map entity scene root must be MapEntityButton.");
		}

		button.Setup(location);
		button.LocationPressed += _locationTooltipLayer.Request;
		return button;
	}

	private async void OnLocationPressed((string MapId, MapLocationDefinition Location, MapEventDefinition? Event) location)
	{
		if (_isHandlingInteraction)
		{
			return;
		}

		_isHandlingInteraction = true;
		_locationTooltipLayer.Dismiss();
		var session = Game.Session;
		var state = session.State;

		try
		{
			await HandleLocationPressedAsync(location);
		}
		catch (OperationCanceledException) when (!ReferenceEquals(session, Game.Session) || !ReferenceEquals(state, session.State))
		{
		}
		catch (Exception exception)
		{
			Game.Logger.Error("Handling map interaction failed.", exception);
			UIRoot.Instance.ShowSuggestion(exception.Message);
		}
		finally
		{
			if (GodotObject.IsInstanceValid(this))
			{
				_isHandlingInteraction = false;
			}
		}
	}

	private async Task HandleLocationPressedAsync((string MapId, MapLocationDefinition Location, MapEventDefinition? Event) location)
	{
		var session = Game.Session;
		BeginLargeMapTimeLightingDeferral();
		MapInteractionResult result;
		try
		{
			result = session.MapService.InteractWithLocation(location);
		}
		catch
		{
			EndLargeMapTimeLightingDeferral();
			throw;
		}

		using var interaction = result;
		if (result.Movement is not null && StorySceneHint.FromCommand(result.Command) is { } destination)
			_ = AssetResolver.PrefetchSceneAsync(destination);
		await PlayLargeMapInteractionMovementAsync(result.Movement);
		if (!ReferenceEquals(session, Game.Session))
		{
			return;
		}

		await session.MapService.ExecuteInteractionAsync(result);
	}

	private void SetSmallMapBackground(Texture2D? texture)
	{
		_smallMapBackground.Texture = texture;
		_smallMapBackground.Visible = texture is not null && !_isStoryPresentationActive;

		if (texture is null)
		{
			_smallMapTimeDim.Hide();
			return;
		}

		ApplySmallMapTimeLighting();
	}

	private void ApplySmallMapTimeLighting()
	{
		if (_isStoryPresentationActive || !_smallMapBackground.Visible || _smallMapBackground.Texture is null)
		{
			_smallMapTimeDim.Hide();
			return;
		}

		var dimAlpha = MapTimeLighting.GetDimAlpha(Game.State.Clock.TimeSlot);
		_smallMapTimeDim.Color = new Color(0f, 0f, 0f, dimAlpha);
		_smallMapTimeDim.Visible = dimAlpha > 0f;
	}

	private static void ClearChildren(Node node)
	{
		foreach (var child in node.GetChildren())
		{
			child.QueueFree();
		}
	}

	private void ApplyStoryPresentationVisibility()
	{
		_locationTooltipLayer.Dismiss();
		if (_isStoryPresentationActive)
		{
			if (_mapBigTab.Visible)
			{
				_largeMapView.Hide();
				_largeMapView.ResetInputState();
			}

			if (_mapSmallTab.Visible)
			{
				_smallMapBackground.Hide();
				_smallMapTimeDim.Hide();
			}

			_smallMapLocationScroll.Hide();
			_bottomBox.Hide();
			_cameraButton.Hide();
			return;
		}

		if (_mapBigTab.Visible)
		{
			_largeMapView.Show();
			_smallMapLocationScroll.Hide();
			_bottomBox.Hide();
			_cameraButton.Hide();
			return;
		}

		_largeMapView.Hide();
		_largeMapView.ResetInputState();
		_smallMapBackground.Visible = _smallMapBackground.Texture is not null;
		ApplySmallMapTimeLighting();
		_smallMapLocationScroll.Show();
		_bottomBox.Show();
		//_cameraButton.Show();
	}
}
