using Game.Core.Definitions;
using Game.Core.Model;

namespace Game.Application;

public enum ItemContainer { Bag, Chest }

public sealed record CraftMaterial(string ItemId, int Quantity, ItemContainer Container = ItemContainer.Bag);
public sealed record CraftRecipe(string ProductId, IReadOnlyList<CraftMaterial> Materials, int Quantity = 1);
public sealed record CraftResult(CraftRecipe Recipe, bool Success, string Message, bool MissingMaterials = false);
public delegate CraftRecipe CraftRecipeRule(CraftRecipe recipe);

/// <summary>Validate both sides against live entries before changing either container.</summary>
public sealed class ItemTransactionService(GameSession session)
{
    private Inventory Resolve(ItemContainer location) => location switch
    {
        ItemContainer.Bag => session.State.Inventory,
        ItemContainer.Chest => session.State.Chest.Inventory,
        _ => throw new ArgumentOutOfRangeException(nameof(location))
    };

    public ChestTransactionResult Transfer(ItemContainer from, InventoryEntry entry, int quantity = 1) =>
        Commit([(from, entry, quantity)], from == ItemContainer.Bag ? ItemContainer.Chest : ItemContainer.Bag,
            entry.Definition, quantity, null, true);

    public ChestTransactionResult Exchange(ItemContainer from, InventoryEntry entry, int consumed,
        ItemContainer to, string rewardId, int quantity = 1, string? instanceData = null) =>
        Commit([(from, entry, consumed)], to, session.ContentRepository.GetItem(rewardId), quantity, instanceData, false);

    // Only stacks are eligible for automatic selection. Never consume individually modified gear by ID.
    public CraftResult Craft(CraftRecipe recipe, ItemContainer to = ItemContainer.Bag)
    {
        if (session.RuntimeServices.TryGet<CraftRecipeRule>(out var rule)) recipe = rule(recipe);
        if (recipe.Materials.Count == 0) throw new ArgumentException("Empty recipe.", nameof(recipe));
        var inputs = new List<(ItemContainer, InventoryEntry, int)>();
        foreach (var group in recipe.Materials.GroupBy(m => (m.Container, m.ItemId)))
        {
            var (container, id) = group.Key;
            var item = session.ContentRepository.GetItem(id);
            var source = Resolve(container);
            var count = group.Sum(m =>
            {
                ArgumentOutOfRangeException.ThrowIfNegativeOrZero(m.Quantity);
                return (long)m.Quantity;
            });
            if (count > int.MaxValue || !source.ContainsStack(item, (int)count))
                return new(recipe, false, $"【{item.Name}】数量不足。", MissingMaterials: true);
            inputs.Add((container, source.GetStack(item), (int)count));
        }
        var result = Commit(inputs, to, session.ContentRepository.GetItem(recipe.ProductId), recipe.Quantity, null, false);
        return new(recipe, result.Success, result.Message);
    }

    private ChestTransactionResult Commit(
        IReadOnlyList<(ItemContainer From, InventoryEntry Entry, int Count)> inputs,
        ItemContainer to, ItemDefinition reward, int quantity, string? instanceData, bool transfer)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quantity);
        var destination = Resolve(to);
        var chest = session.ChestService;
        long chestCost = 0;
        foreach (var (from, input, count) in inputs)
        {
            ArgumentNullException.ThrowIfNull(input);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
            if (!Resolve(from).Entries.Contains(input))
                return ChestTransactionResult.Failed(from == ItemContainer.Bag ? "物品已不在背包中。" : "物品已不在储物箱中。");
            if (input is StackInventoryEntry stack && stack.Quantity < count)
                return ChestTransactionResult.Failed($"【{input.Definition.Name}】数量不足。");
            if (input is EquipmentInstanceInventoryEntry && count != 1)
                return ChestTransactionResult.Failed("独立装备一次只能操作 1 件。");
            if (from == ItemContainer.Chest) chestCost += count;
        }
        var entry = inputs[0].Entry;
        if (to == ItemContainer.Chest)
        {
            if (!chest.CanStore(reward)) return ChestTransactionResult.Failed($"【{reward.Name}】不能放入储物箱。");
            if ((long)session.State.Chest.GetStoredItemCount() + quantity - chestCost > chest.GetCapacity())
                return ChestTransactionResult.Failed("储物箱已经满了。");
        }

        var gear = transfer ? (entry as EquipmentInstanceInventoryEntry)?.Equipment : null;
        if (instanceData != null)
        {
            if (reward is not EquipmentDefinition definition || quantity != 1)
                throw new ArgumentException("Instance data requires one equipment item.");
            gear = session.State.EquipmentInstanceFactory.Create(definition, [], instanceData);
        }
        if (gear != null && destination.Entries.OfType<EquipmentInstanceInventoryEntry>().Any(e => e.Equipment.Id == gear.Id))
            return ChestTransactionResult.Failed("装备实例已存在。");
        if (gear == null && destination.ContainsStack(reward, 1))
        {
            var existing = destination.GetStack(reward);
            if ((long)existing.Quantity + quantity - inputs.Where(i => i.Entry == existing).Sum(i => i.Count) > int.MaxValue)
                return ChestTransactionResult.Failed("物品数量超出上限。");
        }

        foreach (var (from, input, count) in inputs)
        {
            var source = Resolve(from);
            if (input is EquipmentInstanceInventoryEntry equipment)
                source.RemoveEquipmentInstance(equipment.Equipment.Id);
            else source.RemoveItem(input.Definition, count);
        }
        if (gear != null) destination.AddEquipmentInstance(gear);
        else destination.AddItem(reward, quantity);

        if (inputs.Any(i => i.From == ItemContainer.Bag) || to == ItemContainer.Bag) session.Events.Publish(new InventoryChangedEvent());
        if (inputs.Any(i => i.From == ItemContainer.Chest) || to == ItemContainer.Chest) session.Events.Publish(new ChestChangedEvent());
        if (!transfer && to == ItemContainer.Bag) session.Events.Publish(new ItemAcquiredEvent(reward.Id, reward.Name, quantity));
        var action = to == ItemContainer.Chest ? "存入" : "取出";
        return ChestTransactionResult.Succeeded(transfer ? $"{action}【{reward.Name}】 x{quantity}"
            : inputs.Count > 1 ? $"合成成功！获得了【{reward.Name}】！" : $"已用【{entry.Definition.Name}】换取【{reward.Name}】。");
    }
}
