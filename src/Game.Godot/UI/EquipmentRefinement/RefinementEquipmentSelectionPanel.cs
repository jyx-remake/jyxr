using Game.Application;
using Game.Core.Model;
using Game.Core.Story;
using Godot;

namespace Game.Godot.UI;

public partial class RefinementEquipmentSelectionPanel : JyPanel
{
	[Export]
	public PackedScene InventoryItemBoxScene { get; set; } = null!;

	private readonly TaskCompletionSource<InventoryEntry?> _selectionCompletion =
		new(TaskCreationOptions.RunContinuationsAsynchronously);

	private VirtualGrid _gridContainer = null!;
	private Label _titleLabel = null!;
	private Label _hintLabel = null!;
	private Label _emptyLabel = null!;
	private Label _countLabel = null!;
	private ItemTagBar _tagBar = null!;
	private ScrollContainer _scrollContainer = null!;
	private IReadOnlyList<InventoryEntry> _entries = [];
	private string _titleText = "选择洗练装备";
	private string _hintText = "词条最多 5 条，白装也可增加。\n每次 1 元宝，8 选 1，放弃不退。";
	private string _emptyText = "当前分类下没有装备。";
	private string _confirmLabel = "选择";
	private IDisposable? _saveLoadedSubscription;

	public override void _Ready()
	{
		base._Ready();
		_gridContainer = GetNode<VirtualGrid>("%VirtualGrid");
		_titleLabel = GetNode<Label>("%TitleLabel");
		_hintLabel = GetNode<Label>("%HintLabel");
		_emptyLabel = GetNode<Label>("%EmptyLabel");
		_countLabel = GetNode<Label>("%CountLabel");
		_tagBar = GetNode<ItemTagBar>("%TagButtons");
		_scrollContainer = GetNode<ScrollContainer>("%EquipmentScroll");
		_tagBar.SelectionChanged += () =>
		{
			_scrollContainer.ScrollVertical = 0;
			Refresh();
		};
		ClosePanelRequested += () => _selectionCompletion.TrySetResult(null);
		_saveLoadedSubscription = Game.Session.Events.Subscribe<SaveLoadedEvent>(_ => QueueFree());
		Refresh();
	}

	public void Configure(IReadOnlyList<InventoryEntry> entries)
	{
		ArgumentNullException.ThrowIfNull(entries);
		_entries = entries;
		Refresh();
	}

	public void Configure(InventoryEntrySelectionRequest request)
	{
		ArgumentNullException.ThrowIfNull(request);
		_entries = request.Entries;
		_titleText = request.Title;
		_hintText = request.Hint;
		_emptyText = request.EmptyText;
		_confirmLabel = string.IsNullOrWhiteSpace(request.ConfirmLabel) ? "选择" : request.ConfirmLabel;
		Refresh();
	}

	public async Task<InventoryEntry?> AwaitSelectionAsync(CancellationToken cancellationToken = default)
	{
		using var registration = cancellationToken.CanBeCanceled
			? cancellationToken.Register(() =>
			{
				if (_selectionCompletion.TrySetCanceled(cancellationToken) && GodotObject.IsInstanceValid(this))
				{
					QueueFree();
				}
			})
			: default;

		return await _selectionCompletion.Task;
	}

	public override void _ExitTree()
	{
		_saveLoadedSubscription?.Dispose();
		_saveLoadedSubscription = null;
		base._ExitTree();
		if (!_selectionCompletion.Task.IsCompleted)
		{
			_selectionCompletion.TrySetResult(null);
		}
	}

	private void Refresh()
	{
		if (!IsInsideTree())
		{
			return;
		}

		_titleLabel.Text = _titleText;
		_hintLabel.Text = _hintText;
		_hintLabel.Visible = !string.IsNullOrWhiteSpace(_hintText);
		_emptyLabel.Text = _emptyText;

		var distinctTypes = _entries.Select(static entry => entry.Definition.Type).Distinct().Take(2).ToArray();
		ItemType? sharedItemType = distinctTypes.Length == 1 ? distinctTypes[0] : null;
		_tagBar.SetItems(_entries.Select(static entry => entry.Definition), sharedItemType);
		var visibleEntries = _entries
			.Where(entry => _tagBar.Matches(entry.Definition))
			.OrderBy(entry => entry.EntryNumber)
			.ToArray();
		_countLabel.Text = $"{visibleEntries.Length} 项";
		_emptyLabel.Visible = visibleEntries.Length == 0;

		_gridContainer.SetItems(visibleEntries, CreateItemBox, (box, entry, _) => box.Setup(entry));
	}

	private InventoryItemBox CreateItemBox()
	{
		if (InventoryItemBoxScene is null)
		{
			throw new InvalidOperationException("InventoryItemBoxScene is not assigned.");
		}

		var instance = InventoryItemBoxScene.Instantiate();
		if (instance is not InventoryItemBox itemBox)
		{
			instance.QueueFree();
			throw new InvalidOperationException("InventoryItemBox scene root must be InventoryItemBox.");
		}

		itemBox.EntrySelected += OnEntrySelected;
		return itemBox;
	}

	private void OnEntrySelected(InventoryEntry entry)
	{
		if (!_entries.Contains(entry))
		{
			throw new InvalidOperationException("Refinement selection received an entry outside the candidate list.");
		}

		UIRoot.Instance.ShowInventoryEntryDetailPanel(
			entry,
			new DetailPanelAction(
				_confirmLabel,
				true,
				() =>
				{
					CompleteSelection(entry);
					return Task.CompletedTask;
				}));
	}

	private void CompleteSelection(InventoryEntry entry)
	{
		if (_selectionCompletion.TrySetResult(entry))
		{
			QueueFree();
		}
	}

}
