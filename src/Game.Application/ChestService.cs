using Game.Core.Definitions;
using Game.Core.Model;

namespace Game.Application;

public sealed class ChestService
{
    private readonly GameSession _session;
    private GameConfig Config => _session.Config;

    public ChestService(GameSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        _session = session;
    }

    private GameState State => _session.State;
    private ChestState Chest => State.Chest;

    public ChestView Open()
    {
        var entries = Chest.Inventory.Entries
            .OrderBy(entry => entry.EntryNumber)
            .ToList();
        return new ChestView(entries, Chest.GetStoredItemCount(), GetCapacity());
    }

    public IReadOnlyList<InventoryEntry> GetEntries(Func<InventoryEntry, bool>? predicate = null)
    {
        var query = Chest.Inventory.Entries.OrderBy(static entry => entry.EntryNumber);
        return predicate is null
            ? query.ToArray()
            : query.Where(predicate).ToArray();
    }

    public int GetItemCount(string itemId) =>
        GetItemCount(_session.ContentRepository.GetItem(itemId));

    public int GetItemCount(ItemDefinition item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return Chest.Inventory.Entries
            .Where(entry => string.Equals(entry.Definition.Id, item.Id, StringComparison.Ordinal))
            .Sum(static entry => entry is StackInventoryEntry stack ? stack.Quantity : 1);
    }

    public ChestTransactionResult AddItem(string itemId, int quantity = 1) =>
        AddItem(_session.ContentRepository.GetItem(itemId), quantity);

    public ChestTransactionResult AddItem(ItemDefinition item, int quantity = 1)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quantity);

        if (!CanStore(item))
        {
            return ChestTransactionResult.Failed($"【{item.Name}】不能放入储物箱。");
        }

        if ((long)Chest.GetStoredItemCount() + quantity > GetCapacity())
        {
            return ChestTransactionResult.Failed("储物箱已经满了。");
        }

        Chest.Inventory.AddItem(item, quantity);
        PublishChestOnlyChanged();
        return ChestTransactionResult.Succeeded($"存入【{item.Name}】 x{quantity}");
    }

    public ChestTransactionResult RemoveItem(string itemId, int quantity = 1) =>
        RemoveItem(_session.ContentRepository.GetItem(itemId), quantity);

    /// <summary>Exchange one stacked item without exposing an intermediate chest state to subscribers.</summary>
    public ChestTransactionResult ExchangeStackItem(string sourceId, string rewardId)
    {
        var source = _session.ContentRepository.GetItem(sourceId);
        if (!Chest.Inventory.ContainsStack(source, 1))
            return ChestTransactionResult.Failed($"储物箱中【{source.Name}】数量不足。");
        return _session.ItemTransactions.Exchange(ItemContainer.Chest, Chest.Inventory.GetStack(source), 1,
            ItemContainer.Chest, rewardId);
    }

    public ChestTransactionResult RemoveItem(ItemDefinition item, int quantity = 1)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quantity);

        if (Chest.Inventory.ContainsStack(item, quantity))
        {
            Chest.Inventory.RemoveItem(item, quantity);
            PublishChestOnlyChanged();
            return ChestTransactionResult.Succeeded($"移除【{item.Name}】 x{quantity}");
        }

        var stackCount = Chest.Inventory.Entries
            .OfType<StackInventoryEntry>()
            .Where(entry => string.Equals(entry.Definition.Id, item.Id, StringComparison.Ordinal))
            .Sum(static entry => entry.Quantity);
        var instanceEntries = Chest.Inventory.Entries
            .OfType<EquipmentInstanceInventoryEntry>()
            .Where(entry => string.Equals(entry.Definition.Id, item.Id, StringComparison.Ordinal))
            .ToArray();
        if (stackCount + instanceEntries.Length < quantity)
        {
            return ChestTransactionResult.Failed($"储物箱中【{item.Name}】数量不足。");
        }

        var remaining = quantity;
        if (stackCount > 0)
        {
            var stackRemoved = Math.Min(stackCount, remaining);
            Chest.Inventory.RemoveItem(item, stackRemoved);
            remaining -= stackRemoved;
        }

        for (var index = 0; index < remaining; index++)
        {
            Chest.Inventory.RemoveEquipmentInstance(instanceEntries[index].Equipment.Id);
        }

        PublishChestOnlyChanged();
        return ChestTransactionResult.Succeeded($"移除【{item.Name}】 x{quantity}");
    }

    public ChestTransactionResult RemoveEntry(InventoryEntry entry, int quantity = 1)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quantity);

        if (!Chest.Inventory.Entries.Contains(entry))
        {
            return ChestTransactionResult.Failed("该条目不在储物箱中。");
        }

        switch (entry)
        {
            case StackInventoryEntry stack:
                if (quantity > stack.Quantity)
                {
                    return ChestTransactionResult.Failed($"【{entry.Definition.Name}】数量不足。");
                }

                Chest.Inventory.RemoveItem(stack.Definition, quantity);
                break;

            case EquipmentInstanceInventoryEntry equipment:
                if (quantity != 1)
                {
                    return ChestTransactionResult.Failed("独立装备一次只能移除 1 件。");
                }

                Chest.Inventory.RemoveEquipmentInstance(equipment.Equipment.Id);
                break;

            default:
                throw new InvalidOperationException($"Unsupported inventory entry type '{entry.GetType().Name}'.");
        }

        PublishChestOnlyChanged();
        return ChestTransactionResult.Succeeded($"移除【{entry.Definition.Name}】 x{quantity}");
    }

    public ChestTransactionResult DepositItem(string itemId, int quantity = 1)
    {
        var item = _session.ContentRepository.GetItem(itemId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quantity);
        var stack = State.Inventory.Entries
            .OfType<StackInventoryEntry>()
            .FirstOrDefault(entry => string.Equals(entry.Definition.Id, item.Id, StringComparison.Ordinal));
        if (stack is null || stack.Quantity < quantity)
        {
            return ChestTransactionResult.Failed($"【{item.Name}】数量不足。");
        }

        return Deposit(stack, quantity);
    }

    public ChestTransactionResult WithdrawItem(string itemId, int quantity = 1)
    {
        var item = _session.ContentRepository.GetItem(itemId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quantity);
        var stack = Chest.Inventory.Entries
            .OfType<StackInventoryEntry>()
            .FirstOrDefault(entry => string.Equals(entry.Definition.Id, item.Id, StringComparison.Ordinal));
        if (stack is null || stack.Quantity < quantity)
        {
            return ChestTransactionResult.Failed($"【{item.Name}】数量不足。");
        }

        return Withdraw(stack, quantity);
    }

    public ChestTransactionResult Deposit(InventoryEntry entry, int quantity = 1) =>
        _session.ItemTransactions.Transfer(ItemContainer.Bag, entry, quantity);

    public ChestTransactionResult Withdraw(InventoryEntry entry, int quantity = 1) =>
        _session.ItemTransactions.Transfer(ItemContainer.Chest, entry, quantity);

    public bool CanStore(ItemDefinition item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item.Type != ItemType.QuestItem;
    }

    public int GetCapacity() => checked(Config.ChestBaseCapacity + State.Adventure.Round * Config.ChestPerRoundCapacity);

    private void PublishChestOnlyChanged() =>
        _session.Events.Publish(new ChestChangedEvent());
}

public sealed record ChestView(
    IReadOnlyList<InventoryEntry> Entries,
    int StoredItemCount,
    int Capacity);

public sealed record ChestTransactionResult(
    bool Success,
    string Message)
{
    public static ChestTransactionResult Succeeded(string message) => new(true, message);

    public static ChestTransactionResult Failed(string message) => new(false, message);
}
