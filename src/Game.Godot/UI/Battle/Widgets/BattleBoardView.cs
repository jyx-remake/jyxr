using Game.Core.Battle;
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
	private Vector2 _referenceCell;
	private int _cellGap;
	private Vector2 _stride;
	private Vector2 _gap;
	private Vector2 CellSize => _stride - _gap;
	private GridPosition? _hoveredCell;
	private Control? _layoutParent;
	private Node2D _combatantLayer = null!;
	private Node2D _effectLayer = null!;
	private bool _showBaseBoard = true;

	private sealed record QueuedFloatText(string Text, BattleFloatTextStyle Style);

	public event Action<GridPosition>? CellActivated;

	public event Action? BackRequested;

	public event Action<GridPosition?>? HoveredCellChanged;

	public event Action? UnitPresentationPositionChanged;

	public IReadOnlyDictionary<string, GridPosition> PresentedUnitPositions => _presentedUnitPositions;

	public Node2D CombatantLayer => _combatantLayer;

	public Node2D EffectLayer => _effectLayer;

	public IReadOnlyDictionary<string, BattleUnitView> UnitViews => _unitViews;

	public BattleUnitView? TryGetUnitView(string unitId) =>
		_unitViews.TryGetValue(unitId, out var view) ? view : null;

	public Vector2 GetCellCenter(GridPosition position) => ResolveUnitAnchor(position);

	public Rect2 GetCellRect(GridPosition position) => ResolveCellRect(position);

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
		if (GetParent() is Control parent)
		{
			_layoutParent = parent;
			parent.Resized += UpdateBoardLayout;
		}
	}

	public override void _ExitTree()
	{
		if (_layoutParent is not null && GodotObject.IsInstanceValid(_layoutParent))
		{
			_layoutParent.Resized -= UpdateBoardLayout;
		}

		base._ExitTree();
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

		var normalizedGap = Math.Max(0, cellGap);
		var layoutChanged = _gridWidth != gridWidth ||
			_gridHeight != gridHeight ||
			_referenceCell != new Vector2(cellWidth, cellHeight) ||
			_cellGap != normalizedGap;

		_gridWidth = gridWidth;
		_gridHeight = gridHeight;
		_referenceCell = new Vector2(cellWidth, cellHeight);
		_cellGap = normalizedGap;

		_cells.Clear();
		foreach (var cell in cells)
		{
			_cells[cell.Position] = cell;
		}

		if (layoutChanged)
		{
			UpdateBoardLayout();
		}

		QueueRedraw();
	}

	private void UpdateBoardLayout()
	{
		if (_gridWidth <= 0 || _gridHeight <= 0 || !IsInstanceValid(_layoutParent)) return;
		var area = _layoutParent!.Size;
		if (area.X <= 0 || area.Y <= 0) return;

		var count = new Vector2(_gridWidth, _gridHeight);
		// Fit the grid in screen space, keeping space for cells even in very small areas.
		var pitch = area / count;
		var gap = Vector2.One * Mathf.Min(_cellGap, Mathf.Min(pitch.X, pitch.Y) * 0.5f);
		var stride = (area + gap) / count;
		var fit = (stride - gap) / _referenceCell;
		var scale = Mathf.Min(1f, Mathf.Min(fit.X, fit.Y));

		// Preserve fractional cell coordinates during movement and window resizing.
		var oldStride = _stride;
		var oldGap = _gap;
		_stride = stride / scale;
		_gap = gap / scale;
		if (oldStride != Vector2.Zero && (oldStride != _stride || oldGap != _gap))
		{
			Vector2 Remap(Vector2 point) => FromGrid((point + oldGap * 0.5f) / oldStride);
			foreach (var unit in _unitViews.Values)
				unit.Position = Remap(unit.Position);
			foreach (var child in _effectLayer.GetChildren())
				if (child is Node2D effect) effect.Position = Remap(effect.Position);
		}

		Size = area / scale;
		Scale = Vector2.One * scale;
		QueueRedraw();
	}

	private Vector2 FromGrid(Vector2 point) => point * _stride - _gap * 0.5f;

	internal Func<string, bool>? IsReserved { get; set; }

	internal void PrepareUnitView(string unitId) => GetOrCreateUnitView(unitId).Hide();

	public void RenderUnits(IReadOnlyList<BattleBoardUnitVisual> units)
	{
		ArgumentNullException.ThrowIfNull(units);

		var activeUnitIds = new HashSet<string>(StringComparer.Ordinal);
		foreach (var unit in units)
		{
			activeUnitIds.Add(unit.UnitId);
			var wasPresented = _presentedUnitPositions.ContainsKey(unit.UnitId);
			if (wasPresented && IsReserved?.Invoke(unit.UnitId) == true) continue;
			_presentedUnitPositions[unit.UnitId] = unit.Position;
			var unitView = GetOrCreateUnitView(unit.UnitId);
			unitView.Configure(unit);

			var targetPosition = ResolveUnitAnchor(unit.Position);
			if (!wasPresented)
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
		double stepMoveDurationSeconds = StepMoveDurationSeconds)
	{
		if (!_unitViews.TryGetValue(unitId, out var unitView) || path.Count == 0)
		{
			return;
		}

		var instant = mode == BattleMovementPresentationMode.Instant || stepMoveDurationSeconds <= 0d;
		unitView.PlayMoveLoop();
		foreach (var position in instant ? [path[^1]] : path)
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

			if (instant)
			{
				unitView.Position = targetPosition;
				SetPresentedUnitPosition(unitId, position);
				break;
			}

			var start = (unitView.Position + _gap * 0.5f) / _stride;
			var end = new Vector2(position.X + 0.5f, position.Y + 0.5f);
			var tween = CreateTween();
			tween.TweenMethod(Callable.From<float>(progress =>
			{
				if (IsInstanceValid(unitView))
					unitView.Position = FromGrid(start.Lerp(end, progress));
			}), 0f, 1f, stepMoveDurationSeconds);
			tween.Parallel().TweenCallback(Callable.From(() => SetPresentedUnitPosition(unitId, position)))
				.SetDelay(stepMoveDurationSeconds * 0.5d);
			await ToSignal(tween, Tween.SignalName.Finished);
			if (!IsInstanceValid(this) || !IsInsideTree() || !IsInstanceValid(unitView)) return;
		}

		unitView.PlayIdle();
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

	public void PlayAttack(string actingUnitId)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(actingUnitId);

		if (_unitViews.TryGetValue(actingUnitId, out var actingView))
		{
			actingView.PlayAttack();
		}
	}

	public void PlayHit(string unitId)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(unitId);

		if (_unitViews.TryGetValue(unitId, out var unitView))
		{
			unitView.PlayHit();
		}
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
		string? skillAnimationId, bool compact = false)
	{
		ArgumentNullException.ThrowIfNull(impactPositions);
		var speed = 1f;
		if (impactPositions.Count == 0 || AssetResolver.LoadSkillAnimation(skillAnimationId) is not { } library) return;
		if (compact && library.HasAnimation("default"))
			speed = Math.Max(1f, (float)library.GetAnimation("default").Length / .28f);
		await Task.WhenAll(impactPositions.Select(cell =>
			PlayEffectAsync(ResolveUnitAnchor(cell), library, 1, speed)));
	}

	public Task PlaySkillAnimationAtAsync(Vector2 position, string? skillAnimationId) =>
		PlaySkillAnimationAtAsync(position, skillAnimationId, 1, 1);

	public Task PlaySkillAnimationAtAsync(Vector2 position, string? skillAnimationId, float scale, float speed)
	{
		return AssetResolver.LoadSkillAnimation(skillAnimationId) is { } library
			? PlayEffectAsync(position, library, scale, speed)
			: Task.CompletedTask;
	}

	private Task PlayEffectAsync(Vector2 position, AnimationLibrary skillAnimation, float scale, float speed)
	{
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
		effectView.Scale = Vector2.One * scale;
		_effectLayer.AddChild(effectView);
		return effectView.PlayAsync(skillAnimation, speed);
	}

	internal void PlayLegendName(string unitId, string name)
	{
		if (TryGetUnitView(unitId) is not { } unit) return;
		var title = BattleFloatTextScene.Instantiate<BattleFloatText>();
		title.Position = new Vector2(0, -226);
		title.ZIndex = 5;
		unit.AddChild(title);
		title.PlayLegend(name);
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

		PlayFloatTextAt(Size * 0.5f, text, style, popup: true);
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
		position = default;
		if (_stride == Vector2.Zero) return false;
		var index = (point / _stride).Floor();
		if (index.X < 0 || index.X >= _gridWidth || index.Y < 0 || index.Y >= _gridHeight) return false;
		var cell = new GridPosition((int)index.X, (int)index.Y);
		if (!ResolveCellRect(cell).HasPoint(point)) return false;
		position = cell;
		return true;
	}

	private Rect2 ResolveCellRect(GridPosition position) =>
		new(new Vector2(position.X, position.Y) * _stride, CellSize);

	private Vector2 ResolveUnitAnchor(GridPosition position) => ResolveCellRect(position).GetCenter();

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
			while (IsInstanceValid(this) && IsInsideTree() && !IsQueuedForDeletion() &&
			       _queuedFloatTexts.TryGetValue(unitId, out var queue) && queue.Count > 0)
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

			if (IsInstanceValid(this) && IsInsideTree() && !IsQueuedForDeletion() &&
				_queuedFloatTexts.TryGetValue(unitId, out var pendingQueue) &&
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
	int RageLimit,
	int ActionGauge,
	Texture2D? PortraitTexture,
	IReadOnlyList<BattleBoardBuffVisual> Buffs);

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
