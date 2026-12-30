using Game.Core.Affix;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Model.Character;

namespace Game.Application;

public sealed class InventoryService
{
    private readonly GameSession _session;

    public InventoryService(GameSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        _session = session;
    }

    private GameState State => _session.State;

    private Inventory Inventory => State.Inventory;

    private EquipmentInstanceFactory EquipmentInstanceFactory => State.EquipmentInstanceFactory;

    public int GetItemCount(string itemId) =>
        GetItemCount(_session.ContentRepository.GetItem(itemId));

    public int GetItemCount(ItemDefinition item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return Inventory.Entries
            .Where(entry => string.Equals(entry.Definition.Id, item.Id, StringComparison.Ordinal))
            .Sum(static entry => entry is StackInventoryEntry stack ? stack.Quantity : 1);
    }

    public StackInventoryEntry AddItem(string itemId, int quantity = 1) =>
        AddItem(_session.ContentRepository.GetItem(itemId), quantity);

    public StackInventoryEntry AddItem(ItemDefinition item, int quantity = 1)
    {
        ArgumentNullException.ThrowIfNull(item);

        var entry = Inventory.AddItem(item, quantity);
        _session.Events.Publish(new InventoryChangedEvent());
        _session.Events.Publish(new ItemAcquiredEvent(item.Id, item.Name, quantity));
        return entry;
    }

    public InventoryEntry AddEquipmentInstance(
        EquipmentDefinition equipment,
        IReadOnlyList<AffixDefinition>? extraAffixes = null) => AddEquipmentInstance(equipment, extraAffixes, null);

    public InventoryEntry AddEquipmentInstance(EquipmentDefinition equipment,
        IReadOnlyList<AffixDefinition>? extraAffixes, string? instanceData)
    {
        ArgumentNullException.ThrowIfNull(equipment);

        var instance = EquipmentInstanceFactory.Create(equipment, extraAffixes, instanceData);
        var entry = Inventory.AddEquipmentInstance(instance);
        _session.Events.Publish(new InventoryChangedEvent());
        _session.Events.Publish(new ItemAcquiredEvent(equipment.Id, equipment.Name, 1));
        return entry;
    }

    public void RemoveItem(string itemId, int quantity = 1) =>
        RemoveItem(_session.ContentRepository.GetItem(itemId), quantity);

    public void RemoveItem(ItemDefinition item, int quantity = 1)
    {
        ArgumentNullException.ThrowIfNull(item);

        Inventory.RemoveItem(item, quantity);
        _session.Events.Publish(new InventoryChangedEvent());
    }

    public EquipmentInstance RemoveEquipmentInstance(string equipmentInstanceId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(equipmentInstanceId);
        var removed = Inventory.RemoveEquipmentInstance(equipmentInstanceId);
        _session.Events.Publish(new InventoryChangedEvent());
        return removed;
    }

    public void RemoveEntry(InventoryEntry entry, int quantity = 1)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quantity);
        if (!Inventory.Entries.Contains(entry))
        {
            throw new InvalidOperationException("Inventory does not contain the specified entry.");
        }

        switch (entry)
        {
            case StackInventoryEntry stack:
                Inventory.RemoveItem(stack.Definition, quantity);
                break;

            case EquipmentInstanceInventoryEntry equipment:
                if (quantity != 1)
                {
                    throw new ArgumentOutOfRangeException(nameof(quantity), "Equipment instance entries can only be removed one at a time.");
                }

                Inventory.RemoveEquipmentInstance(equipment.Equipment.Id);
                break;

            default:
                throw new InvalidOperationException($"Unsupported inventory entry type '{entry.GetType().Name}'.");
        }

        _session.Events.Publish(new InventoryChangedEvent());
    }

    public void EquipFromStack(string characterId, EquipmentDefinition equipmentDefinition) =>
        EquipFromStack(State.Party.GetMember(characterId), equipmentDefinition);

    public void EquipFromStack(CharacterInstance character, EquipmentDefinition equipmentDefinition)
    {
        ArgumentNullException.ThrowIfNull(character);
        ArgumentNullException.ThrowIfNull(equipmentDefinition);

        Inventory.RemoveItem(equipmentDefinition);
        ReplaceEquippedItem(character, equipmentDefinition.SlotType);
        character.AddEquipmentInstance(EquipmentInstanceFactory.Create(equipmentDefinition));
        character.RebuildSnapshot();
        _session.Events.Publish(new InventoryChangedEvent());
        _session.Events.Publish(new CharacterChangedEvent(character.Id));
    }

    public void EquipInstance(string characterId, string equipmentInstanceId) =>
        EquipInstance(State.Party.GetMember(characterId), equipmentInstanceId);

    public void EquipInstance(CharacterInstance character, string equipmentInstanceId)
    {
        ArgumentNullException.ThrowIfNull(character);
        ArgumentException.ThrowIfNullOrWhiteSpace(equipmentInstanceId);

        var entry = Inventory.GetEquipmentInstanceEntry(equipmentInstanceId);

        var equipment = Inventory.RemoveEquipmentInstance(equipmentInstanceId);
        ReplaceEquippedItem(character, equipment.Definition.SlotType);
        character.AddEquipmentInstance(equipment);
        character.RebuildSnapshot();
        _session.Events.Publish(new InventoryChangedEvent());
        _session.Events.Publish(new CharacterChangedEvent(character.Id));
    }

    public EquipmentInstance UnequipToInventory(string characterId, EquipmentSlotType slotType) =>
        UnequipToInventory(State.Party.GetMember(characterId), slotType);

    public EquipmentInstance UnequipToInventory(CharacterInstance character, EquipmentSlotType slotType)
    {
        ArgumentNullException.ThrowIfNull(character);

        var equipment = character.RemoveEquipment(slotType);
        character.RebuildSnapshot();
        Inventory.AddEquipmentInstance(equipment);
        _session.Events.Publish(new InventoryChangedEvent());
        _session.Events.Publish(new CharacterChangedEvent(character.Id));
        return equipment;
    }

    public void UnequipAllToInventory(CharacterInstance character)
    {
        ArgumentNullException.ThrowIfNull(character);
        if (character.EquippedItems.Count == 0)
        {
            return;
        }

        foreach (var slotType in character.EquippedItems.Keys.ToArray())
        {
            Inventory.AddEquipmentInstance(character.RemoveEquipment(slotType));
        }

        character.RebuildSnapshot();
        _session.Events.Publish(new InventoryChangedEvent());
        _session.Events.Publish(new CharacterChangedEvent(character.Id));
    }

    private void ReplaceEquippedItem(CharacterInstance character, EquipmentSlotType slotType)
    {
        if (character.GetEquipment(slotType) is null)
        {
            return;
        }

        Inventory.AddEquipmentInstance(character.RemoveEquipment(slotType));
    }
}
