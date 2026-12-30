using Game.Application;
using Game.Application.Formatters;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Model.Character;
using Game.Core.Story;
using Godot;

namespace Game.Godot.UI;

public partial class ItemTargetSelectionPanel : JyPanel
{
	[Export]
	public PackedScene TargetCharacterBoxScene { get; set; } = null!;

	private readonly TaskCompletionSource<CharacterInstance?> _partySelectionCompletion =
		new(TaskCreationOptions.RunContinuationsAsynchronously);

	private VirtualGrid _gridContainer = null!;
	private Label _titleLabel = null!;
	private Control _itemUseRow = null!;
	private Label _itemLabel = null!;
	private Label _hintLabel = null!;
	private SpinBox _quantityInput = null!;
	private InventoryEntry? _entry;
	private PartyMemberSelectionRequest? _partyRequest;
	private IDisposable? _saveLoadedSubscription;
	private bool _isUsing;

	public override void _Ready()
	{
		base._Ready();
		_gridContainer = GetNode<VirtualGrid>("%VirtualGrid");
		_titleLabel = GetNode<Label>("%TitleLabel");
		_itemUseRow = GetNode<Control>("%ItemUseRow");
		_itemLabel = GetNode<Label>("%ItemLabel");
		_hintLabel = GetNode<Label>("%HintLabel");
		_quantityInput = GetNode<SpinBox>("%QuantityInput");
		ClosePanelRequested += () => _partySelectionCompletion.TrySetResult(null);
		_saveLoadedSubscription = Game.Session.Events.Subscribe<SaveLoadedEvent>(_ => QueueFree());
		Refresh();
	}

	public override void _ExitTree()
	{
		_saveLoadedSubscription?.Dispose();
		_saveLoadedSubscription = null;
		base._ExitTree();
		if (!_partySelectionCompletion.Task.IsCompleted)
		{
			_partySelectionCompletion.TrySetResult(null);
		}
	}

	public void Configure(InventoryEntry entry)
	{
		ArgumentNullException.ThrowIfNull(entry);
		_partyRequest = null;
		_entry = entry;
		Refresh();
	}

	public void ConfigurePartySelection(PartyMemberSelectionRequest request)
	{
		ArgumentNullException.ThrowIfNull(request);
		_entry = null;
		_partyRequest = request;
		Refresh();
	}

	public async Task<CharacterInstance?> AwaitPartyMemberSelectionAsync(CancellationToken cancellationToken = default)
	{
		using var registration = cancellationToken.CanBeCanceled
			? cancellationToken.Register(() =>
			{
				if (_partySelectionCompletion.TrySetCanceled(cancellationToken) && GodotObject.IsInstanceValid(this))
				{
					QueueFree();
				}
			})
			: default;

		return await _partySelectionCompletion.Task;
	}

	private void Refresh()
	{
		if (!IsInsideTree())
		{
			return;
		}

		if (_partyRequest is not null)
		{
			_titleLabel.Text = _partyRequest.Title;
			_itemUseRow.Visible = false;
			_hintLabel.Text = _partyRequest.Hint;
			_hintLabel.Visible = !string.IsNullOrWhiteSpace(_partyRequest.Hint);
			_gridContainer.SetItems(_partyRequest.Candidates, CreateCharacterBox, (box, candidate, _) =>
				box.Setup(
					candidate.Character,
					candidate.IsEnabled
						? ItemUseTargetCandidate.Enabled(candidate.Character.Id)
						: ItemUseTargetCandidate.Disabled(candidate.Character.Id, candidate.DisabledReason)));
			return;
		}

		if (_entry is null)
		{
			return;
		}

		_titleLabel.Text = "选择人物";
		_itemUseRow.Visible = true;
		_hintLabel.Visible = true;
		var analysis = Game.ItemUseService.Analyze(_entry);
		_itemLabel.Text = _entry.Definition.Name;
		_hintLabel.Text = analysis.Message;
		var maxQuantity = Game.ItemUseService.GetMaxUseQuantity(_entry);
		_quantityInput.MaxValue = Math.Max(1, maxQuantity);
		_quantityInput.Value = 1;
		_quantityInput.Editable = maxQuantity > 1;

		_gridContainer.SetItems(analysis.Targets, CreateCharacterBox, (box, candidate, _) =>
			box.Setup(Game.State.Party.GetMember(candidate.CharacterId), candidate));
	}

	private ItemTargetCharacterBox CreateCharacterBox()
	{
		if (TargetCharacterBoxScene is null)
		{
			throw new InvalidOperationException("TargetCharacterBoxScene is not assigned.");
		}

		var instance = TargetCharacterBoxScene.Instantiate();
		if (instance is not ItemTargetCharacterBox box)
		{
			instance.QueueFree();
			throw new InvalidOperationException("TargetCharacterBox scene root must be ItemTargetCharacterBox.");
		}

		box.TargetSelected += OnTargetSelected;
		return box;
	}

	private async void OnTargetSelected(string characterId)
	{
		if (_partyRequest is not null)
		{
			var matched = _partyRequest.Candidates.FirstOrDefault(candidate =>
				candidate.IsEnabled && string.Equals(candidate.Character.Id, characterId, StringComparison.Ordinal));
			if (matched is not null && _partySelectionCompletion.TrySetResult(matched.Character))
			{
				QueueFree();
			}
			return;
		}

		if (_entry is null || _isUsing)
		{
			return;
		}

		_isUsing = true;
		var entry = _entry;
		var state = Game.State;
		_quantityInput.Apply();
		var quantity = (int)_quantityInput.Value;
		var character = Game.State.Party.GetMember(characterId);
		var candidate = Game.ItemUseService.AnalyzeTarget(entry, character);
		if (!candidate.CanUse)
		{
			UIRoot.Instance.ShowSuggestion(candidate.Reason);
			_isUsing = false;
			return;
		}

		var acceptPartialEffects = false;
		if (candidate.RequiresConfirmation)
		{
			var skippedEffectLines = candidate.SkippedEffects
				.Select(effect => ItemUseEffectFormatter.FormatCn(effect, Game.ContentRepository)
					.Replace('\n', ' '));
			var confirmationText =
				$"以下效果不会生效：\n{string.Join("\n", skippedEffectLines.Select(line => $"• {line}"))}\n\n仍要使用【{entry.Definition.Name}】×{quantity}吗？";
			acceptPartialEffects = await UIRoot.Instance.ShowConfirmAsync(
				confirmationText,
				ConfirmDialogTone.Warning);
			if (!acceptPartialEffects)
			{
				_isUsing = false;
				return;
			}
		}

		if (!GodotObject.IsInstanceValid(this) || IsQueuedForDeletion() || !ReferenceEquals(state, Game.State))
		{
			_isUsing = false;
			return;
		}

		var runsStory = entry.Definition.UseEffects is [RunStoryItemUseEffectDefinition];
		if (runsStory)
		{
			UIRoot.Instance.CloseMainPanel();
			UIRoot.Instance.SetStoryPresentationActive(true);
			QueueFree();
		}

		try
		{
			var result = await Game.ItemUseService.UseBatchAsync(entry, characterId, quantity, acceptPartialEffects);
			if (!result.Success)
			{
				UIRoot.Instance.ShowSuggestion(result.Message);
				return;
			}

			if (entry.Definition is EquipmentDefinition)
			{
				Game.Audio.PlaySfx("音效.装备");
			}
			else if (entry.Definition.Type == ItemType.Booster)
			{
				Game.Audio.PlaySfx("音效.升级");
			}

			if (!result.Message.IsWhiteSpace())
			{
				UIRoot.Instance.ShowToast(result.Message);
			}
			if (!runsStory)
			{
				QueueFree();
			}
		}
		catch (Exception exception)
		{
			Game.Logger.Error("Using inventory item failed.", exception);
			UIRoot.Instance.ShowSuggestion(exception.Message);
		}
		finally
		{
			if (runsStory && GodotObject.IsInstanceValid(UIRoot.Instance))
			{
				UIRoot.Instance.SetStoryPresentationActive(false);
			}
			_isUsing = false;
		}
	}

}
