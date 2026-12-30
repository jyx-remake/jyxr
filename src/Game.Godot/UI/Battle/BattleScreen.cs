using Game.Core.Affix;
using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Model.Skills;
using Game.Presentation.Battle;
using Game.Application;
using Game.Godot.Resources;
using Game.Godot.Audio;
using Godot;
using GameRoot = Game.Godot.Game;

namespace Game.Godot.UI.Battle;

public partial class BattleScreen : Control, IPanelBackTargetProvider
{
	[Export]
	public PackedScene BattleSkillBoxScene { get; set; } = null!;

	[Export]
	public PackedScene BattleItemPanelScene { get; set; } = null!;

	[Export]
	public PackedScene BattleLegendOverlayScene { get; set; } = null!;

	[Export]
	public PackedScene BattleSettlementPanelScene { get; set; } = null!;

	[Export]
	public PackedScene BattleStatusPanelScene { get; set; } = null!;

	[ExportGroup("Board Margins", "BoardMargin")]
	[Export(PropertyHint.Range, "0,600,1")]
	public float BoardMarginLeft { get; set { field = value; ApplyBoardMargins(); } } = 80f;
	[Export(PropertyHint.Range, "0,600,1")]
	public float BoardMarginRight { get; set { field = value; ApplyBoardMargins(); } } = 24f;
	[Export(PropertyHint.Range, "0,480,1")]
	public float BoardMarginTop { get; set { field = value; ApplyBoardMargins(); } } = 250f;
	/// <summary>Extra space above the collapsed avatar frame.</summary>
	[Export(PropertyHint.Range, "0,320,1")]
	public float BoardMarginBottom { get; set { field = value; ApplyBoardMargins(); } }

	private Control? _boardArea;

	private void ApplyBoardMargins()
	{
		if (_boardArea is null) return;
		_boardArea.OffsetLeft = BoardMarginLeft;
		_boardArea.OffsetRight = -BoardMarginRight;
		_boardArea.OffsetTop = BoardMarginTop;
		_boardArea.OffsetBottom = _actionDrawer.CollapsedFrameTopOffset - BoardMarginBottom;
	}

	private BattlePresenter _presenter = null!;

	private BattleDefinition? _battleDefinition;
	private SpecialBattleRequest? _battleRequest;
	private BattleState? _state;
	private BattleFlowContext? _flowContext;
	private BattleFlowStateMachine? _flow;
	private BattleInteractionState? _interaction;
	private bool _isConfigured;
	private Task _startTask = Task.CompletedTask;
	private readonly TaskCompletionSource<bool> _flowFailure =
		new(TaskCreationOptions.RunContinuationsAsynchronously);
	private BattleSettlementController _settlementController = null!;
	private BattleSettingsController _settingsController = null!;
	private BattleEventPresenter _eventPresenter = null!;
	private BattleSkillPresentationController _skillPresentationController = null!;
	private BattleBoardController _boardController = null!;
	private BattleActionPanelController _actionPanelController = null!;
	private BattleSurrenderCoordinator _surrenderCoordinator = null!;
	private IBattleVoiceDirector _voices = null!;
	private BattleRuntimeScope _scope = null!;
	private bool _bound;
	internal BattleRuntimeScope Scope => _scope;
	private IBattlePresentationDirector? _presentationDirector;
	private IBattleVisualPresenter? _visualPresenter;
	internal BattleLayerGroup? Layers { get; private set; }

	private TextureRect _background = null!;
	private Label _titleLabel = null!;
	private Label _subtitleLabel = null!;
	private Label _timelineValueLabel = null!;
	private BaseButton _continuousButton = null!;
	private BaseButton _surrenderButton = null!;
	private BaseButton _speedUpButton = null!;
	private CanvasItem _speedUpActive = null!;
	private BaseButton _autoBattleButton = null!;
	private CanvasItem _autoBattleActive = null!;
	private BattleBoardView _boardGrid = null!;
	private Control _bottomHud = null!;
	private BattleSelectedSkillBox _selectedSkillBox = null!;
	private BaseButton _moveButton = null!;
	private BaseButton _statusButton = null!;
	private BaseButton _itemButton = null!;
	private BaseButton _restButton = null!;
	private BaseButton _endButton = null!;
	private BattleActionDrawer _actionDrawer = null!;
	private HBoxContainer _listContainer = null!;
	private BattleLogDrawer _logDrawer = null!;
	private Control _overlayRoot = null!;
	private PanelHost _panels = null!;
	public Control? BackTarget => _panels.BackTarget;
	private int PlayerTeam => GameRoot.Config.BattlePlayerTeam;
	internal BattlePresenter Presenter => _presenter;

	public override void _Ready()
	{
		_presenter = new BattlePresenter(PlayerTeam);
		_background = GetNode<TextureRect>("%Background");
		_background.Texture = null;
		_titleLabel = GetNode<Label>("%TitleLabel");
		_subtitleLabel = GetNode<Label>("%SubtitleLabel");
		_timelineValueLabel = GetNode<Label>("%TimelineValueLabel");
		_continuousButton = GetNode<BaseButton>("%ContinuousButton");
		_surrenderButton = GetNode<BaseButton>("%SurrenderButton");
		_speedUpButton = GetNode<BaseButton>("%SpeedUpButton");
		_speedUpActive = GetNode<CanvasItem>("%SpeedUpActive");
		_autoBattleButton = GetNode<BaseButton>("%AutoBattleButton");
		_autoBattleActive = GetNode<CanvasItem>("%AutoBattleActive");
		_boardGrid = GetNode<BattleBoardView>("%BoardGrid");
		_bottomHud = GetNode<Control>("%BottomHud");
		_selectedSkillBox = GetNode<BattleSelectedSkillBox>("%BattleSelectedSkillBox");
		_actionDrawer = GetNode<BattleActionDrawer>("%BattleActionDrawer");
		var margins = GameRoot.Config.BattleBoardMargins;
		BoardMarginLeft = margins.Left ?? BoardMarginLeft;
		BoardMarginRight = margins.Right ?? BoardMarginRight;
		BoardMarginTop = margins.Top ?? BoardMarginTop;
		BoardMarginBottom = margins.Bottom ?? BoardMarginBottom;
		_boardArea = GetNode<Control>("%BoardArea");
		ApplyBoardMargins();
		_moveButton = _actionDrawer.MoveButton;
		_statusButton = _actionDrawer.StatusButton;
		_itemButton = _actionDrawer.ItemButton;
		_restButton = _actionDrawer.RestButton;
		_endButton = _actionDrawer.EndButton;
		_listContainer = GetNode<HBoxContainer>("%ListContainer");
		_logDrawer = GetNode<BattleLogDrawer>("%BattleLogDrawer");
		_overlayRoot = GetNode<Control>("%OverlayRoot");
		_panels = new PanelHost(_overlayRoot);
		_scope = new BattleRuntimeScope(this);
		_boardController = new BattleBoardController(
			_boardGrid,
			_presenter,
			PlayerTeam,
			() => _state,
			() => _flowContext?.GetReachablePositions() ?? new Dictionary<GridPosition, int>(),
			units =>
			{
				if (!_scope.IsCurrent()) return;
				_visualPresenter?.OnUnitsCommitted(units);
				Layers?.Send(layer => layer.UnitsCommitted(units));
			});
		_surrenderCoordinator = new BattleSurrenderCoordinator(
			() => _flow,
			() => _flowContext,
			exception => _flowFailure.TrySetException(exception));
		_actionPanelController = new BattleActionPanelController(
			_presenter,
			PlayerTeam,
			() => _state,
			() => _flowContext?.Engine,
			DispatchIntent,
			_surrenderCoordinator.Request,
			new BattleActionPanelView(
				_selectedSkillBox,
				_moveButton,
				_statusButton,
				_itemButton,
				_restButton,
				_endButton,
				_surrenderButton,
				_actionDrawer,
				_listContainer,
				_panels),
			new BattleActionPanelScenes(
				BattleSkillBoxScene,
				BattleItemPanelScene,
				BattleStatusPanelScene));
		_settingsController = new BattleSettingsController(
			_boardGrid,
			_speedUpActive,
			_autoBattleActive,
			_continuousButton,
			() => Automation,
			IsInsideTree,
			AppendLog);
		_settlementController = new BattleSettlementController(
			this,
			BattleSettlementPanelScene,
			_panels,
			_presenter,
			AppendLog);
		_boardGrid.CellActivated += position => DispatchIntent(new BattleUiIntent.ActivateCell(position));
		_boardGrid.HoveredCellChanged += position => DispatchIntent(new BattleUiIntent.HoverCell(position));
		_boardGrid.BackRequested += () => DispatchIntent(new BattleUiIntent.Back());
		_boardGrid.UnitPresentationPositionChanged += RefreshBoardForPresentedUnitPosition;
		_speedUpButton.Pressed += _settingsController.ToggleSpeedUp;
		_autoBattleButton.Pressed += () =>
		{
			if (CanToggleAutomation(_autoBattleButton)) DispatchIntent(new BattleUiIntent.ToggleAutoBattle());
		};
		_continuousButton.Pressed += () => TryToggleContinuous();
		_actionPanelController.BindButtons();
		_settingsController.RefreshButtons();

		_bound = true;
		if (_isConfigured)
		{
			_startTask = StartBattleAsync();
		}
	}

	private BattleAutomation Automation => _flowContext?.Automation ?? default;

	private bool CanToggleAutomation(BaseButton button) =>
		_flow is not null && !button.Disabled && IsVisibleInTree() && !GetTree().Paused &&
		!_panels.HasPanels && !_surrenderCoordinator.IsConfirming;

	private bool TryToggleContinuous()
	{
		if (!CanToggleAutomation(_continuousButton))
		{
			return false;
		}

		DispatchIntent(new BattleUiIntent.ToggleContinuous());
		return true;
	}

	public override void _Input(InputEvent @event)
	{
		if (@event is InputEventKey { Pressed: true, Echo: false, Keycode: Key.R, CtrlPressed: false, MetaPressed: false, AltPressed: false }
			&& TryToggleContinuous())
		{
			GetViewport().SetInputAsHandled();
			return;
		}
		if (@event is not InputEventMouseButton { Pressed: true } button ||
			button.ButtonIndex is not (MouseButton.WheelUp or MouseButton.WheelDown))
		{
			return;
		}

		var hovered = GetViewport().GuiGetHoveredControl();
		if (hovered is null ||
			(hovered != this && hovered != _boardGrid &&
			 !_boardGrid.IsAncestorOf(hovered) && !_logDrawer.IsAncestorOf(hovered)))
		{
			return;
		}

		if (_logDrawer.TryScroll(button))
		{
			GetViewport().SetInputAsHandled();
		}
	}

	public async Task<bool> AwaitBattleAsync(CancellationToken cancellationToken = default)
	{
		if (!_bound || !_isConfigured) throw new InvalidOperationException("Configure the battle and enter the tree before awaiting.");
		using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _scope.Token);
		var completionTask = _settlementController.AwaitAsync(linked.Token);
		try
		{
			await _startTask.WaitAsync(linked.Token);
			var completed = await Task.WhenAny(completionTask, _flowFailure.Task).WaitAsync(cancellationToken);
			await completed;
			return await completionTask;
		}
		catch
		{
			_settlementController.Cancel();
			if (GodotObject.IsInstanceValid(this)) QueueFree();
			throw;
		}
	}

	public override void _Process(double delta)
	{
		if (_bound && !_scope.IsCurrent())
		{
			_scope.Cancel();
			if (!IsQueuedForDeletion()) QueueFree();
		}
	}

	public override void _ExitTree()
	{
		_bound = false;
		_scope?.Cancel();
		_settlementController?.Cancel();
		if (_surrenderCoordinator != null) BattleRuntimeScope.Protect(_surrenderCoordinator.Cancel);
		if (_settingsController != null) BattleRuntimeScope.Protect(_settingsController.RestoreTimeScale);
		BattleRuntimeScope.Protect(() => GameRoot.Audio.StopVoice(this));
		_scope?.Dispose();
		_visualPresenter = null;
		Layers = null;
		_presentationDirector = null;
		base._ExitTree();
	}

	private async Task StartBattleAsync()
	{
		if (_battleDefinition is null || _battleRequest is null)
		{
			throw new InvalidOperationException("Battle screen has not been configured.");
		}

		var background = PrepareBattleBackgroundAsync(_battleDefinition);
		PlayBattleMusic(_battleDefinition);
		_state = GameRoot.BattleService.BuildBattleState(_battleRequest);
		_titleLabel.Text = _battleDefinition.Name;
		_bottomHud.Hide();
		_speedUpButton.Disabled = _autoBattleButton.Disabled = _continuousButton.Disabled = true;
		await Task.WhenAll(background, _boardController.PrepareUnitsAsync(_state, _scope,
			percent => _subtitleLabel.Text = $"正在准备战斗 {percent}%"));
		_scope.Check();
		_flowContext = new BattleFlowContext(this, _state);
		_flow = new BattleFlowStateMachine(_flowContext, _scope.Token);
		_flow.BackgroundTaskFailed += exception => _flowFailure.TrySetException(exception);
		var voiceFactory = GameRoot.Session.RuntimeServices.GetRequired<IBattleVoiceDirectorFactory>();
		_voices = _scope.Own(voiceFactory.Create(new BattleVoiceDirectorCreationContext(
			GameRoot.Config,
			(clip, priority) => _scope.IsCurrent() && GameRoot.Audio.TryPlayVoice(this, clip, (int)priority),
			() => System.Environment.TickCount64,
			Random.Shared,
			clip => _scope.IsCurrent() && AssetResolver.LoadAudio(clip) is not null,
			GameRoot.State.Story.Fields)));
		var directorFactory = GameRoot.Session.RuntimeServices.GetRequired<IBattlePresentationDirectorFactory>();
		_presentationDirector = _scope.Own(directorFactory.Create(new BattlePresentationDirectorCreationContext(
			_battleDefinition,
			_state,
			GameRoot.ContentRepository,
			GameRoot.Config,
			GameRoot.State.Story.Fields,
			() => Automation)));
		_skillPresentationController = new BattleSkillPresentationController(
			this,
			_scope,
			_voices,
			_boardGrid,
			_presentationDirector,
			() => _visualPresenter ?? throw new InvalidOperationException("Battle visual presenter has not been initialized."),
			() => _eventPresenter,
			() => Automation.Continuous);
		_boardGrid.IsReserved = _skillPresentationController.IsReserved;
		_eventPresenter = new BattleEventPresenter(
			_boardGrid,
			_voices,
			_logDrawer,
			() => _state,
			_skillPresentationController.Schedule,
			message =>
			{
				_scope.Check();
				_presentationDirector?.OnMessagePresented(message);
				_scope.Check();
				_visualPresenter?.OnMessagePresented(message);
				Layers?.Send(layer => layer.MessagePresented(message));
			},
			() => Automation.Continuous);
		var visualFactory = GameRoot.Session.RuntimeServices.GetRequired<IBattleVisualPresenterFactory>();
		GameRoot.Session.RuntimeServices.TryGet<IBattleStyle>(out var style);
		var visualContext = new BattleVisualPresenterContext(
			this,
			_boardGrid,
			_overlayRoot,
			BattleLegendOverlayScene,
			_battleDefinition,
			_state,
			_voices,
			_presentationDirector,
			GameRoot.ContentRepository,
			GameRoot.Config,
			GameRoot.State.Story.Fields,
			AppendLog,
			_scope.IsCurrent)
			{ Style = style, BattleInstanceId = _scope.Id, CancellationToken = _scope.Token, GetAutomation = () => Automation };
		_visualPresenter = _scope.Own(visualFactory.Create(visualContext));
		var layers = GameRoot.Session.RuntimeServices.GetRequired<BattleVisualLayers>();
		if (GameRoot.Session.RuntimeServices.TryGet<IBattleMotion>(out var motion))
			layers = layers.Add("engine.motion", c => new BattleMotionLayer(c, motion));
		Layers = layers.Create(visualContext, _scope);
		_presentationDirector.OnBattleStarted();
		_visualPresenter.OnBattleStarted();
		Layers.Send(layer => layer.Started());
		_settingsController.Load();
		_eventPresenter.Clear();
		AppendLog($"战斗开始：{_battleDefinition.Name}");
		_flowContext.StartBattle();
		await _flow.StartAsync();
	}

	private async Task PrepareBattleBackgroundAsync(BattleDefinition battle)
	{
		var texture = await AssetResolver.PrepareBackgroundAsync(battle.Background);
		_scope.Check();
		_background.Texture = texture;
	}

	private static void PlayBattleMusic(BattleDefinition battle)
	{
		if (!string.IsNullOrWhiteSpace(battle.Music))
		{
			GameRoot.Audio.PlayBgm(battle.Music);
			return;
		}

		GameRoot.Audio.PlayBgm(GameRoot.Config.RandomBattleMusics);
	}

	internal void RenderInteraction(BattleInteractionState interaction)
	{
		if (_state is null || !_scope.IsCurrent())
		{
			return;
		}

		_interaction = interaction;
		var header = _presenter.CreateHeader(_state, interaction.Kind);
		_titleLabel.Text = _battleDefinition?.Name ?? header.Title;
		_subtitleLabel.Text = header.Subtitle;
		_timelineValueLabel.Text = header.TimelineTick.ToString();
		_boardController.RenderInteraction(interaction);
		RefreshControlAvailability(interaction);
		_settingsController.RefreshButtons();
	}

	internal void BeginActionPresentation(BattleInteractionState interaction) =>
		RenderInteraction(interaction);

	internal void CommitBattleStateToView(BattleInteractionState interaction)
	{
		if (_state is null || !_scope.IsCurrent())
		{
			return;
		}

		_interaction = interaction;
		var header = _presenter.CreateHeader(_state, interaction.Kind);
		_titleLabel.Text = _battleDefinition?.Name ?? header.Title;
		_subtitleLabel.Text = header.Subtitle;
		_timelineValueLabel.Text = header.TimelineTick.ToString();
		_boardController.Commit(interaction);
		_presentationDirector?.OnStateCommitted(interaction);
		RefreshControlAvailability(interaction, refreshPanel: true);
		_settingsController.RefreshButtons();
	}

	public void Configure(SpecialBattleRequest request)
	{
		ArgumentNullException.ThrowIfNull(request);
		ArgumentException.ThrowIfNullOrWhiteSpace(request.BattleId);
		ArgumentNullException.ThrowIfNull(request.SelectedCharacterIds);

		if (_isConfigured) throw new InvalidOperationException("A battle screen can only be configured once. Create a new screen for the next battle.");
		_battleDefinition = GameRoot.ContentRepository.GetBattle(request.BattleId);
		_battleRequest = request;
		_isConfigured = true;

		if (_bound)
		{
			_startTask = StartBattleAsync();
		}
	}

	internal void PresentCommandResult(BattleCommandResult<BattleActionResult> result)
	{
		_eventPresenter.AppendMessages(result.Messages);
		if (result.Failure is null)
		{
			return;
		}

		UIRoot.Instance.ShowToast(BattleCommandFailurePresenter.Format(result.Failure), ToastTone.Error);
		GameRoot.Logger.Warning(
			$"Battle command rejected: reason={result.Failure.Reason}, " +
			$"remainingTurns={result.Failure.RemainingTurns?.ToString() ?? "none"}.");
	}

	internal void AppendMessages(IReadOnlyList<BattleMessage> messages) =>
		_eventPresenter.AppendMessages(messages);

	internal void AppendLog(string text) => _eventPresenter.AppendLog(text);

	internal void BindState(BattleState state) => _state = state;

	internal async Task ShowBattleEndedAsync(bool isWin)
	{
		_scope.Check();
		_surrenderCoordinator.Cancel();
		await _skillPresentationController.FinishImpactsAsync();
		_scope.Check();
		_boardController.Commit(_interaction!);
		_presentationDirector?.OnBattleEnded(isWin);
		_visualPresenter?.OnBattleEnded(isWin);
		Layers?.Send(layer => layer.Ended(isWin));
		_settingsController.Save();
		await _settlementController.CompleteAsync(isWin, _state, _battleRequest);
	}

	internal Task<InventoryEntry?> ShowItemPanelAsync() =>
		_actionPanelController.ShowItemPanelAsync();

	internal void ShowStatusPanel() => _actionPanelController.ShowStatusPanel();

	internal void OnAutomationChanged(BattleAutomation automation)
	{
		if (_scope.IsCurrent())
		{
			_presentationDirector?.OnAutomationChanged(automation);
			if (_scope.IsCurrent())
				_visualPresenter?.OnAutomationChanged(automation);
			if (_scope.IsCurrent())
				Layers?.Send(layer => layer.AutomationChanged(automation));
		}
		RefreshGlobalControls();
	}

	internal void RefreshGlobalControls()
	{
		if (_interaction is not null)
		{
			RefreshControlAvailability(_interaction);
			_settingsController.RefreshButtons();
		}
	}

	internal void ApplyActingUnitFacing(BattleUnit actingUnit) => _boardGrid.ApplyUnitFacing(actingUnit.Id, actingUnit.Facing);

	internal BattleBoardUnitVisual[] CaptureUnits(IReadOnlySet<string> ids) =>
		_boardController.CaptureUnits(_state!, ids);

	internal Task PaceTurnAsync(string actor, long ticks) => _skillPresentationController.PaceTurnAsync(actor, ticks);

	internal Task PlayMoveAsync(BattleUnit actingUnit, GridPosition origin, IReadOnlyList<GridPosition> movementPath) =>
		_skillPresentationController.PlayMoveAsync(actingUnit, origin, movementPath);

	internal Task PlayMoveRollbackAsync(BattleUnit actingUnit) =>
		_skillPresentationController.PlayMoveRollbackAsync(actingUnit);

	internal Task PlayRestAsync(BattleUnit actingUnit, IReadOnlyList<BattleMessage> messages) =>
		_skillPresentationController.PlayRestAsync(actingUnit, messages);

	internal Task PlaySkillAsync(
		BattleUnit actingUnit,
		SkillInstance skill,
		BattleCommandResult<BattleActionResult> result) =>
		_skillPresentationController.PlaySkillAsync(actingUnit, skill, result);

	private BattleUiCapabilities ResolveCapabilities(BattleInteractionState interaction) =>
		_flowContext?.IsSurrenderRequested == true
			? interaction.Capabilities with
			{
				CanActivateBoard = false,
				CanSelectMove = false,
				CanSelectSkill = false,
				CanOpenItem = false,
				CanRest = false,
				CanEndAction = false,
				CanOpenStatus = false,
				CanSurrender = false,
			}
			: interaction.Capabilities;

	private void RefreshControlAvailability(BattleInteractionState interaction, bool refreshPanel = false)
	{
		var wasVisible = _bottomHud.Visible;
		_bottomHud.Visible = !GameRoot.UserSettings.Current.HideBattleHudDuringAutomatedTurns ||
			(_flowContext?.ActingUnit?.Team == PlayerTeam && !Automation.IsAutomated);
		if (_bottomHud.Visible && (refreshPanel || !wasVisible))
			_actionPanelController.Render(interaction);
		_actionPanelController.RefreshActions(ResolveCapabilities(interaction));
		_speedUpButton.Disabled = interaction.Kind == BattleFlowStateKind.BattleEnded;
		_autoBattleButton.Disabled = interaction.Kind == BattleFlowStateKind.BattleEnded ||
			_flowContext?.IsSurrenderRequested == true;
		_continuousButton.Disabled = _autoBattleButton.Disabled;
		_continuousButton.Visible = interaction.Kind != BattleFlowStateKind.BattleEnded;
	}

	private void DispatchIntent(BattleUiIntent intent)
	{
		if (_flow is not null)
		{
			_ = ObserveIntentAsync(_flow.DispatchAsync(intent));
		}
	}

	private void RefreshBoardForPresentedUnitPosition()
	{
		if (_interaction is not null && _state is not null && IsInsideTree())
		{
			_boardController.RenderInteraction(_interaction);
		}
	}

	private async Task ObserveIntentAsync(Task task)
	{
		try
		{
			await task;
		}
		catch (Exception exception)
		{
			_flowFailure.TrySetException(exception);
		}
	}

}
