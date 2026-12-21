using Game.Core.Affix;
using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Definitions.Skills;
using Game.Presentation.Battle;
using Game.Core.Model;
using Game.Godot.Resources;
using Godot;

namespace Game.Godot.UI.Battle;

public partial class BattleBoardView : Control
{
	private const int CellTextFontSize = 13;
	private const double StepMoveDurationSeconds = 0.3d;
	private const double FloatTextQueueInitialDelaySeconds = 0.1d;
	private const double FloatTextQueueSpacingSeconds = 0.4d;
	private const float FloatTextHeadOffsetY = 90f;
	private static readonly Color BorderColor = new(0f, 0f, 0f, 0.45f);
	private static readonly Color TextColor = Colors.White;

	[Export]
	public PackedScene BattleUnitViewScene { get; set; } = null!;

	[Export]
	public PackedScene BattleSkillViewScene { get; set; } = null!;

	[Export]
	public PackedScene BattleFloatTextScene { get; set; } = null!;

	private readonly Dictionary<GridPosition, BattleBoardCellVisual> _cells = [];
	private readonly Dictionary<string, BattleUnitView> _unitViews = new(StringComparer.Ordinal);
	private readonly Dictionary<string, GridPosition> _presentedUnitPositions = new(StringComparer.Ordinal);
	private readonly Dictionary<string, Queue<QueuedFloatText>> _queuedFloatTexts = new(StringComparer.Ordinal);
	private readonly HashSet<string> _processingFloatTextUnits = new(StringComparer.Ordinal);

	private int _gridWidth;
	private int _gridHeight;
	private int _cellWidth;
	private int _cellHeight;
	private int _cellGap;
	private GridPosition? _hoveredCell;
	private Node2D _combatantLayer = null!;
	private Node2D _effectLayer = null!;
	private bool _showBaseBoard = true;

	private sealed record QueuedFloatText(string Text, BattleFloatTextStyle Style);

	public event Action<GridPosition>? CellActivated;

	public event Action? BackRequested;

	public event Action<GridPosition?>? HoveredCellChanged;

	public event Action? UnitPresentationPositionChanged;

	public IReadOnlyDictionary<string, GridPosition> PresentedUnitPositions => _presentedUnitPositions;

	public bool ShowBaseBoard
	{
		get => _showBaseBoard;
		set
		{
			if (_showBaseBoard == value)
			{
				return;
			}

			_showBaseBoard = value;
			QueueRedraw();
		}
	}

	public override void _Ready()
	{
		_combatantLayer = GetNode<Node2D>("%CombatantLayer");
		_effectLayer = GetNode<Node2D>("%EffectLayer");
	}

	public void RenderGrid(
		int gridWidth,
		int gridHeight,
		int cellWidth,
		int cellHeight,
		int cellGap,
		IReadOnlyList<BattleBoardCellVisual> cells)
	{
		ArgumentOutOfRangeException.ThrowIfLessThan(gridWidth, 1);
		ArgumentOutOfRangeException.ThrowIfLessThan(gridHeight, 1);
		ArgumentOutOfRangeException.ThrowIfLessThan(cellWidth, 1);
		ArgumentOutOfRangeException.ThrowIfLessThan(cellHeight, 1);
		ArgumentNullException.ThrowIfNull(cells);

		_gridWidth = gridWidth;
		_gridHeight = gridHeight;
		_cellWidth = cellWidth;
		_cellHeight = cellHeight;
		_cellGap = Math.Max(0, cellGap);

		_cells.Clear();
		foreach (var cell in cells)
		{
			_cells[cell.Position] = cell;
		}

		CustomMinimumSize = new Vector2(
			_gridWidth * _cellWidth + Math.Max(0, _gridWidth - 1) * _cellGap,
			_gridHeight * _cellHeight + Math.Max(0, _gridHeight - 1) * _cellGap);
		QueueRedraw();
	}

	public void RenderUnits(IReadOnlyList<BattleBoardUnitVisual> units)
	{
		ArgumentNullException.ThrowIfNull(units);

		var activeUnitIds = new HashSet<string>(StringComparer.Ordinal);
		foreach (var unit in units)
		{
			activeUnitIds.Add(unit.UnitId);
			_presentedUnitPositions[unit.UnitId] = unit.Position;
			var isExistingView = _unitViews.TryGetValue(unit.UnitId, out var unitView);
			unitView ??= GetOrCreateUnitView(unit.UnitId);
			unitView.Configure(unit);

			var targetPosition = ResolveUnitAnchor(unit.Position);
			if (!isExistingView)
			{
				unitView.Position = targetPosition;
				unitView.PlayIdle();
				continue;
			}

			if (unitView.Position.DistanceSquaredTo(targetPosition) > 1f)
			{
				unitView.Position = targetPosition;
				unitView.PlayIdle();
			}
			else
			{
				unitView.Position = targetPosition;
			}
		}

		foreach (var staleUnitId in _unitViews.Keys.Except(activeUnitIds, StringComparer.Ordinal).ToArray())
		{
			if (_unitViews.Remove(staleUnitId, out var staleView))
			{
				staleView.QueueFree();
			}

			_queuedFloatTexts.Remove(staleUnitId);
			_processingFloatTextUnits.Remove(staleUnitId);
			_presentedUnitPositions.Remove(staleUnitId);
		}
	}

	public async Task PlayUnitMoveAsync(
		string unitId,
		IReadOnlyList<GridPosition> path,
		BattleMovementPresentationMode mode,
		MoveAfterimageAffix? afterimage = null)
	{
		if (!_unitViews.TryGetValue(unitId, out var unitView) || path.Count == 0)
		{
			return;
		}

		unitView.PlayMoveLoop();
		if (afterimage is not null && mode == BattleMovementPresentationMode.Step)
		{
			var tint = afterimage.ColorName == "原色"
				? Colors.Transparent : new Color(BattleVisualColors.Palette[afterimage.ColorName]);
			unitView.StartAfterimages(afterimage.Count, afterimage.Seconds, afterimage.Opacity, tint);
		}
		var previousDirection = Vector2.Zero;
		foreach (var position in mode == BattleMovementPresentationMode.Instant ? [path[^1]] : path)
		{
			var targetPosition = ResolveUnitAnchor(position);
			if (targetPosition.X < unitView.Position.X)
			{
				unitView.ApplyFacing(BattleFacing.Left);
			}
			else if (targetPosition.X > unitView.Position.X)
			{
				unitView.ApplyFacing(BattleFacing.Right);
			}

			if (mode == BattleMovementPresentationMode.Instant)
			{
				unitView.Position = targetPosition;
				SetPresentedUnitPosition(unitId, position);
				break;
			}

			var direction = unitView.Position.DirectionTo(targetPosition);
			if (afterimage is not null && previousDirection != Vector2.Zero && !direction.IsEqualApprox(previousDirection))
			{
				unitView.ResetAfterimages();
			}
			previousDirection = direction;
			var midpoint = unitView.Position.Lerp(targetPosition, 0.5f);
			await TweenUnitPositionAsync(unitView, midpoint, StepMoveDurationSeconds * 0.5d);
			SetPresentedUnitPosition(unitId, position);
			if (afterimage is not null && position == path[^1])
				unitView.FadeAfterimages(StepMoveDurationSeconds * 0.5d);
			await TweenUnitPositionAsync(unitView, targetPosition, StepMoveDurationSeconds * 0.5d);
		}

		unitView.PlayIdle();
	}

	private async Task TweenUnitPositionAsync(BattleUnitView unitView, Vector2 targetPosition, double durationSeconds)
	{
		var tween = CreateTween();
		tween.TweenProperty(unitView, "position", targetPosition, durationSeconds)
			.SetTrans(Tween.TransitionType.Linear)
			.SetEase(Tween.EaseType.InOut);
		await ToSignal(tween, Tween.SignalName.Finished);
	}

	private void SetPresentedUnitPosition(string unitId, GridPosition position)
	{
		if (_presentedUnitPositions.TryGetValue(unitId, out var current) && current == position)
		{
			return;
		}

		_presentedUnitPositions[unitId] = position;
		UnitPresentationPositionChanged?.Invoke();
	}

	internal void PlayAttack(BattleVisualPlan plan, double impactDelay)
	{
		if (_unitViews.TryGetValue(plan.CasterId, out var actingView))
		{
			actingView.PlayAttack();
			if (plan.Attack is { } motion)
				actingView.AnimateAttack(ResolveUnitAnchor(plan.Origin).DirectionTo(ResolveUnitAnchor(plan.Aim)),
					motion.Windup, motion.Lunge, impactDelay);
		}
	}

	internal void PlayHit(string unitId, GridPosition? origin, HitMotion? motion)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(unitId);

		if (_unitViews.TryGetValue(unitId, out var unitView))
		{
			unitView.PlayHit();
			if (motion is not null && origin is { } source)
				unitView.AnimateHit(ResolveUnitAnchor(source).DirectionTo(unitView.Position),
					motion.Recoil, motion.Flash, motion.Seconds);
		}
	}

	internal void PlayTriggerAnimation(string unitId, BattleTriggerAnimation animation)
	{
		if (_unitViews.TryGetValue(unitId, out var view) && view.Visible &&
			AssetResolver.LoadSkillAnimation(animation.Animation) is { } library)
			view.PlayTriggerAnimation(BattleSkillViewScene, library, animation.Size, animation.Speed);
	}

	public void ApplyUnitFacing(string unitId, BattleFacing facing)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(unitId);

		if (_unitViews.TryGetValue(unitId, out var unitView))
		{
			unitView.ApplyFacing(facing);
		}
	}

	public async Task PlaySkillImpactAsync(
		IReadOnlyList<GridPosition> impactPositions,
		string? skillAnimationId)
	{
		ArgumentNullException.ThrowIfNull(impactPositions);

		Task? firstImpactTask = null;
		foreach (var impactPosition in impactPositions)
		{
			var impactTask = PlaySkillAnimationAtAsync(ResolveUnitAnchor(impactPosition), skillAnimationId);
			if (firstImpactTask is null)
			{
				firstImpactTask = impactTask;
			}
			else
			{
				_ = impactTask;
			}
		}

		if (firstImpactTask is not null)
		{
			await firstImpactTask;
		}
	}

	public Task PlaySkillAnimationAtAsync(Vector2 position, string? skillAnimationId)
	{
		var skillAnimation = AssetResolver.LoadSkillAnimation(skillAnimationId);
		if (skillAnimation is null)
		{
			return Task.CompletedTask;
		}

		if (BattleSkillViewScene is null)
		{
			throw new InvalidOperationException("BattleSkillViewScene is not assigned.");
		}

		var instance = BattleSkillViewScene.Instantiate();
		if (instance is not BattleSkillView effectView)
		{
			instance.QueueFree();
			throw new InvalidOperationException("Battle skill view scene root must be BattleSkillView.");
		}

		effectView.Position = position;
		_effectLayer.AddChild(effectView);
		return effectView.PlayAsync(skillAnimation);
	}

	public void PlayFloatText(string unitId, string text, BattleFloatTextStyle style)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(unitId);
		ArgumentException.ThrowIfNullOrWhiteSpace(text);

		if (!_unitViews.ContainsKey(unitId))
		{
			return;
		}

		if (!_queuedFloatTexts.TryGetValue(unitId, out var queue))
		{
			queue = new Queue<QueuedFloatText>();
			_queuedFloatTexts[unitId] = queue;
		}

		queue.Enqueue(new QueuedFloatText(text, style));
		if (_processingFloatTextUnits.Add(unitId))
		{
			ProcessFloatTextQueueAsync(unitId);
		}
	}

	public void PlayPopupText(string text, BattleFloatTextStyle style)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(text);

		PlayFloatTextAt(CustomMinimumSize * 0.5f, text, style, popup: true);
	}

	public void PlaySpeech(string unitId, string text)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(unitId);
		ArgumentException.ThrowIfNullOrWhiteSpace(text);

		if (_unitViews.TryGetValue(unitId, out var unitView))
		{
			unitView.ShowSpeech(text);
		}
	}

	public override void _Draw()
	{
		base._Draw();
		var font = GetThemeDefaultFont();
		if (font is null)
		{
			return;
		}

		for (var y = 0; y < _gridHeight; y++)
		{
			for (var x = 0; x < _gridWidth; x++)
			{
				var position = new GridPosition(x, y);
				if (!_cells.TryGetValue(position, out var cell))
				{
					continue;
				}

				var rect = ResolveCellRect(position);
				if (_showBaseBoard || cell.HasOverlay)
				{
					DrawRect(rect, cell.Color);
				}

				if (_showBaseBoard)
				{
					DrawRect(rect, BorderColor, false, 2f);
					DrawCellText(font, rect, cell.Label);
				}
			}
		}
	}

	public override void _GuiInput(InputEvent @event)
	{
		base._GuiInput(@event);

		switch (@event)
		{
			case InputEventMouseMotion motion:
				UpdateHoveredCell(motion.Position);
				break;
			case InputEventMouseButton { ButtonIndex: MouseButton.Left } button:
				UpdateHoveredCell(button.Position);
				if (!button.Pressed &&
					TryGetCellAt(button.Position, out var position) &&
					_cells.TryGetValue(position, out var cell) &&
					cell.IsInteractive)
				{
					CellActivated?.Invoke(position);
				}
				break;
			case InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: false } button:
				UpdateHoveredCell(button.Position);
				BackRequested?.Invoke();
				break;
		}
	}

	public override void _Notification(int what)
	{
		base._Notification(what);
		if (what == NotificationMouseExit && _hoveredCell is not null)
		{
			_hoveredCell = null;
			HoveredCellChanged?.Invoke(null);
		}
	}

	private void UpdateHoveredCell(Vector2 mousePosition)
	{
		GridPosition? hovered = TryGetCellAt(mousePosition, out var position) &&
			_cells.TryGetValue(position, out var cell) &&
			cell.IsInteractive
			? position
			: null;
		if (_hoveredCell == hovered)
		{
			return;
		}

		_hoveredCell = hovered;
		HoveredCellChanged?.Invoke(hovered);
	}

	private bool TryGetCellAt(Vector2 point, out GridPosition position)
	{
		if (_cellWidth <= 0 || _cellHeight <= 0)
		{
			position = default;
			return false;
		}

		var strideX = _cellWidth + _cellGap;
		var strideY = _cellHeight + _cellGap;
		var x = Mathf.FloorToInt(point.X / strideX);
		var y = Mathf.FloorToInt(point.Y / strideY);
		if (x < 0 || x >= _gridWidth || y < 0 || y >= _gridHeight)
		{
			position = default;
			return false;
		}

		var localX = point.X - x * strideX;
		var localY = point.Y - y * strideY;
		if (localX > _cellWidth || localY > _cellHeight)
		{
			position = default;
			return false;
		}

		position = new GridPosition(x, y);
		return true;
	}

	private Rect2 ResolveCellRect(GridPosition position) =>
		new(
			position.X * (_cellWidth + _cellGap),
			position.Y * (_cellHeight + _cellGap),
			_cellWidth,
			_cellHeight);

	private Vector2 ResolveUnitAnchor(GridPosition position)
	{
		var rect = ResolveCellRect(position);
		return new Vector2(
			rect.Position.X + rect.Size.X * 0.5f,
			rect.Position.Y + rect.Size.Y * 0.5f);
	}

	private BattleUnitView GetOrCreateUnitView(string unitId)
	{
		if (_unitViews.TryGetValue(unitId, out var existingView))
		{
			return existingView;
		}

		if (BattleUnitViewScene is null)
		{
			throw new InvalidOperationException("BattleUnitViewScene is not assigned.");
		}

		var instance = BattleUnitViewScene.Instantiate();
		if (instance is not BattleUnitView unitView)
		{
			instance.QueueFree();
			throw new InvalidOperationException("Battle unit view scene root must be BattleUnitView.");
		}

		unitView.Name = $"Unit_{unitId}";
		_combatantLayer.AddChild(unitView);
		_unitViews[unitId] = unitView;
		return unitView;
	}

	private void PlayFloatTextAt(Vector2 position, string text, BattleFloatTextStyle style, bool popup = false)
	{
		if (BattleFloatTextScene is null)
		{
			throw new InvalidOperationException("BattleFloatTextScene is not assigned.");
		}

		var instance = BattleFloatTextScene.Instantiate();
		if (instance is not BattleFloatText floatText)
		{
			instance.QueueFree();
			throw new InvalidOperationException("Battle float text scene root must be BattleFloatText.");
		}

		floatText.Position = position;
		_effectLayer.AddChild(floatText);
		if (popup)
		{
			floatText.PlayPopup(text, BattleFloatTextTheme.ResolveColor(style));
			return;
		}

		floatText.Play(text, BattleFloatTextTheme.ResolveColor(style));
	}

	private async void ProcessFloatTextQueueAsync(string unitId)
	{
		try
		{
			await ToSignal(GetTree().CreateTimer(FloatTextQueueInitialDelaySeconds), SceneTreeTimer.SignalName.Timeout);
			while (_queuedFloatTexts.TryGetValue(unitId, out var queue) && queue.Count > 0)
			{
				var item = queue.Dequeue();
				if (_unitViews.TryGetValue(unitId, out var unitView))
				{
					PlayFloatTextAt(unitView.Position + new Vector2(0f, -FloatTextHeadOffsetY), item.Text, item.Style);
				}

				await ToSignal(GetTree().CreateTimer(FloatTextQueueSpacingSeconds), SceneTreeTimer.SignalName.Timeout);
			}
		}
		finally
		{
			_processingFloatTextUnits.Remove(unitId);
			if (_queuedFloatTexts.TryGetValue(unitId, out var queue) && queue.Count == 0)
			{
				_queuedFloatTexts.Remove(unitId);
			}

			if (_queuedFloatTexts.TryGetValue(unitId, out var pendingQueue) &&
				pendingQueue.Count > 0 &&
				_processingFloatTextUnits.Add(unitId))
			{
				ProcessFloatTextQueueAsync(unitId);
			}
		}
	}

	private void DrawCellText(Font font, Rect2 rect, string text)
	{
		if (string.IsNullOrWhiteSpace(text))
		{
			return;
		}

		var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
		if (lines.Length == 0)
		{
			return;
		}

		var lineHeight = CellTextFontSize + 6f;
		var totalHeight = lines.Length * lineHeight;
		var startY = rect.Position.Y + (rect.Size.Y - totalHeight) * 0.5f + CellTextFontSize;
		for (var index = 0; index < lines.Length; index++)
		{
			var line = lines[index];
			var size = font.GetStringSize(line, HorizontalAlignment.Left, -1, CellTextFontSize);
			var x = rect.Position.X + (rect.Size.X - size.X) * 0.5f;
			var y = startY + index * lineHeight;
			DrawString(font, new Vector2(x, y), line, HorizontalAlignment.Left, -1, CellTextFontSize, TextColor);
		}
	}
}

public sealed record BattleBoardCellVisual(
	GridPosition Position,
	string Label,
	Color Color,
	bool IsInteractive,
	bool HasOverlay);

public sealed record BattleBoardUnitVisual(
	string UnitId,
	string Name,
	GridPosition Position,
	BattleFacing Facing,
	AnimationLibrary? AnimationLibrary,
	bool IsActing,
	bool IsAlive,
	bool IsPlayerUnit,
	int Hp,
	int MaxHp,
	int Mp,
	int MaxMp,
	int Rage,
	int ActionGauge,
	Texture2D? PortraitTexture,
	IReadOnlyList<BattleBoardBuffVisual> Buffs,
	BattleAppearance? Appearance,
	bool EnhancedPresentation);

public sealed record BattleBoardBuffVisual(
	string Name,
	bool IsDebuff,
	int Level,
	int RemainingTurns);

public enum BattleMovementPresentationMode
{
	Instant,
	Step,
}
