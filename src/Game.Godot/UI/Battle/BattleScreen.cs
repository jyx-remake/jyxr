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

	private TextureRect _background = null!;
	private Label _titleLabel = null!;
	private Label _subtitleLabel = null!;
	private Label _timelineValueLabel = null!;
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
		_surrenderButton = GetNode<BaseButton>("%SurrenderButton");
		_speedUpButton = GetNode<BaseButton>("%SpeedUpButton");
		_speedUpActive = GetNode<CanvasItem>("%SpeedUpActive");
		_autoBattleButton = GetNode<BaseButton>("%AutoBattleButton");
		_autoBattleActive = GetNode<CanvasItem>("%AutoBattleActive");
		_boardGrid = GetNode<BattleBoardView>("%BoardGrid");
		_bottomHud = GetNode<Control>("%BottomHud");
		_selectedSkillBox = GetNode<BattleSelectedSkillBox>("%BattleSelectedSkillBox");
		_actionDrawer = GetNode<BattleActionDrawer>("%BattleActionDrawer");
		_moveButton = _actionDrawer.MoveButton;
		_statusButton = _actionDrawer.StatusButton;
		_itemButton = _actionDrawer.ItemButton;
		_restButton = _actionDrawer.RestButton;
		_endButton = _actionDrawer.EndButton;
		_listContainer = GetNode<HBoxContainer>("%ListContainer");
		_logDrawer = GetNode<BattleLogDrawer>("%BattleLogDrawer");
		_overlayRoot = GetNode<Control>("%OverlayRoot");
		_panels = new PanelHost(_overlayRoot);
		var originalState = GameRoot.State;
		bool IsCurrent() => GodotObject.IsInstanceValid(this) && IsInsideTree() && !IsQueuedForDeletion() &&
			ReferenceEquals(originalState, GameRoot.State);
		IBattleVoiceDirector voices = new BattleVoiceDirector(GameRoot.Config,
			(clip, priority) => IsCurrent() && GameRoot.Audio.TryPlayVoice(this, clip, (int)priority),
			() => System.Environment.TickCount64, Random.Shared,
			clip => IsCurrent() && AssetResolver.LoadAudio(clip) is not null);
		_skillPresentationController = new BattleSkillPresentationController(
			this,
			voices,
			_boardGrid,
			_overlayRoot,
			BattleLegendOverlayScene,
			() => _eventPresenter);
		_eventPresenter = new BattleEventPresenter(
			_boardGrid,
			voices,
			_logDrawer,
			() => _state,
			_skillPresentationController.Schedule);
		_boardController = new BattleBoardController(
			_boardGrid,
			_presenter,
			PlayerTeam,
			() => _state,
			() => _flowContext?.GetReachablePositions() ?? new Dictionary<GridPosition, int>());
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
			() => _flowContext?.IsAutoBattleEnabled == true,
			enabled => _flowContext?.SetAutoBattleEnabled(enabled),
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
		_autoBattleButton.Pressed += () => DispatchIntent(new BattleUiIntent.ToggleAutoBattle());
		_actionPanelController.BindButtons();
		_settingsController.RefreshButtons();

		if (_isConfigured)
		{
			_startTask = StartBattleAsync();
		}
	}

	public override void _Input(InputEvent @event)
	{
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
		var completionTask = _settlementController.AwaitAsync(cancellationToken);
		try
		{
			await _startTask.WaitAsync(cancellationToken);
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

	public override void _ExitTree()
	{
		GameRoot.Audio.StopVoice(this);
		_surrenderCoordinator.Cancel();
		_settingsController.RestoreTimeScale();
		base._ExitTree();
		_settlementController.Cancel();
	}

	private async Task StartBattleAsync()
	{
		if (_battleDefinition is null || _battleRequest is null)
		{
			throw new InvalidOperationException("Battle screen has not been configured.");
		}

		ApplyBattlePresentation(_battleDefinition);
		_state = GameRoot.BattleService.BuildBattleState(_battleRequest);
		_flowContext = new BattleFlowContext(this, _state);
		_flow = new BattleFlowStateMachine(_flowContext);
		_flow.BackgroundTaskFailed += exception => _flowFailure.TrySetException(exception);
		_settingsController.Load();
		_eventPresenter.Clear();
		AppendLog($"战斗开始：{_battleDefinition.Name}");
		_flowContext.StartBattle();
		await _flow.StartAsync();
	}

	private void ApplyBattlePresentation(BattleDefinition battle)
	{
		_background.Texture = AssetResolver.LoadTexture(battle.Background);
		if (!string.IsNullOrWhiteSpace(battle.Music))
		{
			GameRoot.Audio.PlayBgm(battle.Music);
			return;
		}

		GameRoot.Audio.PlayBgm(GameRoot.Config.RandomBattleMusics);
	}

	internal void RenderInteraction(BattleInteractionState interaction)
	{
		if (_state is null || !IsInsideTree())
		{
			return;
		}

		_interaction = interaction;
		var header = _presenter.CreateHeader(_state, interaction.Kind);
		_titleLabel.Text = _battleDefinition?.Name ?? header.Title;
		_subtitleLabel.Text = header.Subtitle;
		_timelineValueLabel.Text = header.TimelineTick.ToString();
		_boardController.RenderInteraction(interaction);
		_actionPanelController.RefreshActions(ResolveCapabilities(interaction));
		RefreshControlAvailability(interaction);
		_settingsController.RefreshButtons();
	}

	internal void BeginActionPresentation(BattleInteractionState interaction) =>
		RenderInteraction(interaction);

	internal void CommitBattleStateToView(BattleInteractionState interaction)
	{
		if (_state is null || !IsInsideTree())
		{
			return;
		}

		_interaction = interaction;
		var header = _presenter.CreateHeader(_state, interaction.Kind);
		_titleLabel.Text = _battleDefinition?.Name ?? header.Title;
		_subtitleLabel.Text = header.Subtitle;
		_timelineValueLabel.Text = header.TimelineTick.ToString();
		_boardController.Commit(interaction);
		_actionPanelController.Render(interaction);
		RefreshControlAvailability(interaction);
		_settingsController.RefreshButtons();
	}

	public void Configure(SpecialBattleRequest request)
	{
		ArgumentNullException.ThrowIfNull(request);
		ArgumentException.ThrowIfNullOrWhiteSpace(request.BattleId);
		ArgumentNullException.ThrowIfNull(request.SelectedCharacterIds);

		_battleDefinition = GameRoot.ContentRepository.GetBattle(request.BattleId);
		_battleRequest = request;
		_isConfigured = true;

		if (IsInsideTree())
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

	internal Task ShowBattleEndedAsync(bool isWin)
	{
		_surrenderCoordinator.Cancel();
		_settingsController.Save();
		return _settlementController.CompleteAsync(isWin, _state, _battleRequest);
	}

	internal Task<InventoryEntry?> ShowItemPanelAsync() =>
		_actionPanelController.ShowItemPanelAsync();

	internal void ShowStatusPanel() => _actionPanelController.ShowStatusPanel();

	internal void PresentAutoBattleSetting(bool enabled)
	{
		_settingsController.PresentAutoBattle(enabled);
		RefreshGlobalControls();
	}

	internal void RefreshGlobalControls()
	{
		if (_interaction is not null)
		{
			_actionPanelController.RefreshActions(ResolveCapabilities(_interaction));
			RefreshControlAvailability(_interaction);
			_settingsController.RefreshButtons();
		}
	}

	internal void ApplyActingUnitFacing(BattleUnit actingUnit) => _boardGrid.ApplyUnitFacing(actingUnit.Id, actingUnit.Facing);

	internal Task PlayMoveAsync(BattleUnit actingUnit, IReadOnlyList<GridPosition> movementPath) =>
		_skillPresentationController.PlayMoveAsync(actingUnit, movementPath);

	internal Task PlayMoveRollbackAsync(BattleUnit actingUnit) =>
		_skillPresentationController.PlayMoveRollbackAsync(actingUnit);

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

	private void RefreshControlAvailability(BattleInteractionState interaction)
	{
		_bottomHud.Visible = !GameRoot.UserSettings.Current.HideBattleHudDuringAutomatedTurns ||
			(_flowContext?.ActingUnit?.Team == PlayerTeam && !_flowContext.IsAutoBattleEnabled);
		_speedUpButton.Disabled = interaction.Kind == BattleFlowStateKind.BattleEnded;
		_autoBattleButton.Disabled = interaction.Kind == BattleFlowStateKind.BattleEnded ||
			_flowContext?.IsSurrenderRequested == true;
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
