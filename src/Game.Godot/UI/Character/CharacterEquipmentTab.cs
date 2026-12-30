using Game.Application;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Model.Character;
using Godot;

namespace Game.Godot.UI;

public partial class CharacterEquipmentTab : Control
{
	[Export]
	public PackedScene EquipmentSelectionPanelScene { get; set; } = null!;

	[Export] public PackedScene ButtonScene { get; set; } = null!;
	[Export] public PackedScene BoxScene { get; set; } = null!;
	[Export] public Texture2D EmptyTexture { get; set; } = null!;
	[Export] public global::Godot.Collections.Dictionary<string, Texture2D> Textures { get; set; } = new();
	private readonly List<(EquipmentSlotDefinition Slot, JyButton Button, CharacterEquipmentBox Box, Label? Label)> _slots = [];
	private HBoxContainer _slotContainer = null!;
	private CharacterInstance? _character;
	public bool IsReadOnly { get; set; }

	public override void _Ready()
	{
		_slotContainer = GetNode<HBoxContainer>("%SlotContainer");
		foreach (var slot in Game.Session.Config.EquipmentSlots)
		{
			var button = ButtonScene.Instantiate<JyButton>();
			button.CustomMinimumSize = new Vector2(200, 200);
			button.TooltipText = slot.Name;
			_slotContainer.AddChild(button);
			Label? label = null;
			if (Textures.TryGetValue(slot.Id.Id, out var texture)) button.TextureNormal = texture;
			else
			{
				button.TextureNormal = EmptyTexture;
				label = new Label { Text = slot.Name, MouseFilter = MouseFilterEnum.Ignore,
					HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
				label.AddThemeFontSizeOverride("font_size", Math.Clamp(132 / slot.Name.Length, 18, 56));
				label.AddThemeConstantOverride("outline_size", 8);
				button.AddChild(label);
				label.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
			}
			var box = BoxScene.Instantiate<CharacterEquipmentBox>();
			box.Visible = false;
			button.AddChild(box);
			box.Position = new Vector2(9, 6);
			box.Size = new Vector2(180, 180);
			box.PivotOffset = new Vector2(90, 90);
			box.Scale = Vector2.One * 1.4048016f;
			ConnectSlot(button, box, slot.Id);
			_slots.Add((slot, button, box, label));
		}
		Refresh();
	}

	public void Setup(CharacterInstance character)
	{
		ArgumentNullException.ThrowIfNull(character);
		_character = character;
		Refresh();
	}

	private void Refresh()
	{
		if (!IsInsideTree() || _character is null)
		{
			return;
		}

		int count = 0;
		foreach (var (slot, button, box, label) in _slots)
		{
			SyncSlot(slot.Id, box);
			if (label != null) label.Visible = !box.Visible;
			button.Visible = !slot.Optional || box.Visible || HasEquipmentInContentOrInventory(slot.Id);
			if (button.Visible) count++;
		}
		_slotContainer.AddThemeConstantOverride("separation", count switch { <= 3 => 50, 4 => 40, _ => 25 });
	}

	private static bool HasEquipmentInContentOrInventory(EquipmentSlotType slotType)
	{
		if (Game.State.Inventory.Entries.Any(entry =>
			entry.Definition is EquipmentDefinition equipment && equipment.SlotType == slotType))
		{
			return true;
		}

		return Game.Session.ContentRepository.GetItems()
			.OfType<EquipmentDefinition>()
			.Any(equipment => equipment.SlotType == slotType);
	}

	private void SyncSlot(
		EquipmentSlotType slotType,
		CharacterEquipmentBox box)
	{
		var equipment = _character!.GetEquipment(slotType);
		if (equipment is null)
		{
			box.Visible = false;
			return;
		}

		box.Setup(equipment);
		box.Visible = true;
	}

	private void ConnectSlot(JyButton slotButton, CharacterEquipmentBox equipmentBox, EquipmentSlotType slotType)
	{
		slotButton.Pressed += () => OpenSlot(slotType);
		slotButton.GuiInput += inputEvent => OnSlotGuiInput(inputEvent, slotType);
		equipmentBox.EquipmentPrimaryClicked += () => OpenSlot(slotType);
		equipmentBox.EquipmentSecondaryClicked += () => Unequip(slotType);
	}

	private void OnSlotGuiInput(InputEvent inputEvent, EquipmentSlotType slotType)
	{
		if (IsReadOnly)
		{
			return;
		}

		if (inputEvent is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Right })
		{
			return;
		}

		UIRoot.Instance.ConsumeRightClick();
		Unequip(slotType);
		GetViewport().SetInputAsHandled();
	}

	private void OpenSlot(EquipmentSlotType slotType)
	{
		if (_character is null)
		{
			return;
		}

		var equipment = _character.GetEquipment(slotType);
		if (equipment is null)
		{
			if (IsReadOnly)
			{
				return;
			}

			ShowEquipmentSelection(slotType);
			return;
		}

		ShowEquipmentDetail(slotType, equipment);
	}

	private void ShowEquipmentDetail(EquipmentSlotType slotType, EquipmentInstance equipment)
	{
		if (IsReadOnly)
		{
			UIRoot.Instance.ShowEquipmentDetailPanel(equipment);
			return;
		}

		var action = new DetailPanelAction(
			"卸下",
			true,
			() =>
			{
				Unequip(slotType);
				return Task.CompletedTask;
			});
		UIRoot.Instance.ShowEquipmentDetailPanel(equipment, action);
	}

	private void ShowEquipmentSelection(EquipmentSlotType slotType)
	{
		if (_character is null || IsReadOnly)
		{
			return;
		}

		if (EquipmentSelectionPanelScene is null)
		{
			throw new InvalidOperationException("EquipmentSelectionPanelScene is not assigned.");
		}

		var instance = EquipmentSelectionPanelScene.Instantiate();
		if (instance is not CharacterEquipmentSelectionPanel panel)
		{
			instance.QueueFree();
			throw new InvalidOperationException("EquipmentSelectionPanel scene root must be CharacterEquipmentSelectionPanel.");
		}

		panel.Configure(_character.Id, slotType);
		UIRoot.Instance.ShowModalPanel(panel);
	}

	private void Unequip(EquipmentSlotType slotType)
	{
		if (IsReadOnly)
		{
			return;
		}

		if (_character is null || _character.GetEquipment(slotType) is null)
		{
			UIRoot.Instance.ShowSuggestion("该装备槽为空。");
			return;
		}

		try
		{
			var equipment = Game.InventoryService.UnequipToInventory(_character, slotType);
			Game.Audio.PlaySfx("音效.装备");
			UIRoot.Instance.ShowToast($"卸下【{equipment.Definition.Name}】");
		}
		catch (Exception exception)
		{
			Game.Logger.Error("Unequipping character equipment failed.", exception);
			UIRoot.Instance.ShowSuggestion(exception.Message);
		}
	}
}
