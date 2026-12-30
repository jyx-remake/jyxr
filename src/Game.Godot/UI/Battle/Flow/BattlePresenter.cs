using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Presentation.Battle;
using Game.Core.Model;
using Game.Core.Model.Skills;
using Game.Application;

namespace Game.Godot.UI.Battle;

public sealed class BattlePresenter
{
	private readonly int _playerTeam;

	public BattlePresenter(int playerTeam)
	{
		_playerTeam = playerTeam;
	}

	internal BattleHeaderView CreateHeader(BattleState state, BattleFlowStateKind mode)
	{
		ArgumentNullException.ThrowIfNull(state);
		var actingUnit = TryGetActingUnit(state);
		var title = actingUnit is null
			? "战场"
			: $"行动：{actingUnit.Character.Name}";
		var subtitle = mode switch
		{
			BattleFlowStateKind.WaitingTimeline => "等待行动点推进",
			BattleFlowStateKind.UnitActing => "选择行动",
			BattleFlowStateKind.SelectingMove => "选择移动目标",
			BattleFlowStateKind.SelectingSkillTarget => "选择技能目标",
			BattleFlowStateKind.SelectingItem => "选择物品",
			BattleFlowStateKind.SelectingItemTarget => "选择物品目标",
			BattleFlowStateKind.PresentingAction => "行动中",
			BattleFlowStateKind.AutomatedTurn => "自动行动",
			BattleFlowStateKind.BattleEnded => "战斗结束",
			_ => string.Empty,
		};
		return new BattleHeaderView(title, subtitle, state.Tick);
	}

	public IReadOnlyList<BattleCellView> CreateCells(
		BattleState state,
		IReadOnlyDictionary<string, GridPosition>? presentedUnitPositions = null)
	{
		ArgumentNullException.ThrowIfNull(state);

		var actingUnitId = state.CurrentAction?.ActingUnitId;
		// Parallel moves can share a displayed cell between commits. The tile shows
		// the actor first, then the settled occupant. Unit sprites remain independent.
		var unitsByPosition = new Dictionary<GridPosition, BattleUnit>(state.Units.Count);
		foreach (var candidate in state.Units)
		{
			if (!candidate.IsAlive) continue;
			var cell = presentedUnitPositions?.GetValueOrDefault(candidate.Id, candidate.Position) ?? candidate.Position;
			if (!unitsByPosition.TryGetValue(cell, out var current) || candidate.Id == actingUnitId ||
				(current.Id != actingUnitId && candidate.Position == cell))
				unitsByPosition[cell] = candidate;
		}
		var cells = new List<BattleCellView>(state.Grid.Width * state.Grid.Height);
		for (var y = 0; y < state.Grid.Height; y++)
		{
			for (var x = 0; x < state.Grid.Width; x++)
			{
				var position = new GridPosition(x, y);
				if (state.Grid.IsBlocked(position)) continue;
				unitsByPosition.TryGetValue(position, out var unit);
				cells.Add(new BattleCellView(
					position,
					string.Empty,
					unit is not null,
					unit?.Team == _playerTeam,
					IsDead: false,
					unit is not null && string.Equals(unit.Id, actingUnitId, StringComparison.Ordinal)));
			}
		}

		return cells;
	}

	public BattleUnitPanelView CreateUnitPanel(BattleState state)
	{
		ArgumentNullException.ThrowIfNull(state);
		var unit = TryGetActingUnit(state);
		if (unit is null)
		{
			return new BattleUnitPanelView("无行动单位", string.Empty);
		}

		var detail =
			$"HP {unit.Hp}/{unit.MaxHp}\n" +
			$"MP {unit.Mp}/{unit.MaxMp}\n" +
			$"怒气 {unit.Rage}\n" +
			$"行动 {(int)Math.Round(unit.ActionGauge, MidpointRounding.AwayFromZero)}\n" +
			$"集气 {unit.ActionSpeed:0.##}\n" +
			$"移动 {unit.MovePower}";
		return new BattleUnitPanelView(unit.Character.Name, detail);
	}

	public IReadOnlyList<BattleSkillOptionView> CreateSkillList(BattleState state, BattleEngine engine, BattleUnit unit)
	{
		ArgumentNullException.ThrowIfNull(state);
		ArgumentNullException.ThrowIfNull(engine);
		ArgumentNullException.ThrowIfNull(unit);

		return BattleSkillCatalog.CollectSelectableSkills(unit)
			.Select(skill => engine.EvaluateSkillAvailability(state, unit.Id, skill))
			.Select(availability => new BattleSkillOptionView(
				availability,
				$"{availability.Skill.Name}  MP {availability.MpCost}  怒 {availability.Skill.RageCost}"))
			.ToList();
	}

	public IReadOnlyList<BattleItemView> CreateItemList(Inventory inventory)
	{
		ArgumentNullException.ThrowIfNull(inventory);
		return inventory.Entries
			.Where(static entry =>
				entry.Definition.Type == ItemType.Consumable &&
				entry.Definition.UseEffects.Count > 0)
			.Select(static entry => new BattleItemView(entry, FormatInventoryEntry(entry)))
			.ToList();
	}

	public BattleSettlementView CreateSettlementView(bool isWin, OrdinaryBattleVictorySettlement? settlement)
	{
		if (!isWin || settlement is null)
		{
			return new BattleSettlementView(
				"战斗失败",
				string.Empty,
				string.Empty,
				[],
				"确定");
		}

		var detail = $"获得金钱：{settlement.Silver}           获得经验：{settlement.ExperiencePerMember}/每人";
		var yuanbao = settlement.Rewards.OfType<YuanbaoRewardGrant>().Sum(static reward => reward.Quantity);
		if (yuanbao > 0)
		{
			detail += $"           获得元宝：{yuanbao}";
		}

		return new BattleSettlementView(
			"战斗胜利",
			detail,
			"获得物品",
			CreateRewardItems(settlement.Rewards),
			"确定");
	}

	public static BattleUnit? TryGetActingUnit(BattleState state) =>
		state.CurrentAction is { } context
			? state.TryGetUnit(context.ActingUnitId)
			: null;

	private static string FormatInventoryEntry(InventoryEntry entry) =>
		entry switch
		{
			StackInventoryEntry stack => $"{stack.Definition.Name} x{stack.Quantity}",
			EquipmentInstanceInventoryEntry equipment => equipment.Equipment.Definition.Name,
			_ => entry.Definition.Name,
		};

	private static IReadOnlyList<BattleSettlementRewardView> CreateRewardItems(IReadOnlyList<RewardGrant> rewards)
	{
		ArgumentNullException.ThrowIfNull(rewards);

		var entries = new List<BattleSettlementRewardView>(rewards.Count);
		long entryNumber = 1;
		foreach (var reward in rewards)
		{
			switch (reward)
			{
				case StackItemRewardGrant stack:
					entries.Add(new BattleSettlementInventoryRewardView(
						new StackInventoryEntry(entryNumber++, stack.Item, stack.Quantity)));
					break;
				case EquipmentRewardGrant equipment:
					var extraAffixes = equipment.Rolls.SelectMany(static roll => roll.Affixes).ToArray();
					var equipmentInstance = new EquipmentInstance(
						$"settlement_reward_{entryNumber:D8}",
						equipment.Equipment,
						extraAffixes);
					entries.Add(new BattleSettlementInventoryRewardView(
						new EquipmentInstanceInventoryEntry(entryNumber++, equipmentInstance)));
					break;
				case SkillMaxLevelRewardGrant fragment:
					entries.Add(new BattleSettlementSkillFragmentRewardView(
						fragment.DisplayName,
						fragment.Kind,
						fragment.SkillId,
						fragment.Quantity));
					break;
				case YuanbaoRewardGrant:
					break;
				default:
					throw new NotSupportedException($"Unsupported reward grant type '{reward.GetType().Name}'.");
			}
		}

		return entries;
	}
}

public sealed record BattleHeaderView(string Title, string Subtitle, long TimelineTick);

public sealed record BattleCellView(
	GridPosition Position,
	string Label,
	bool HasUnit,
	bool IsPlayerUnit,
	bool IsDead,
	bool IsActing);

public sealed record BattleUnitPanelView(string Title, string Detail);

public sealed record BattleSkillOptionView(BattleSkillAvailability Availability, string Label)
{
	public SkillInstance Skill => Availability.Skill;

	public bool IsAvailable => Availability.IsAvailable;
}

public sealed record BattleItemView(InventoryEntry Entry, string Label);

public sealed record BattleSettlementView(
	string Title,
	string Detail,
	string RewardHeader,
	IReadOnlyList<BattleSettlementRewardView> RewardEntries,
	string ConfirmText);

public abstract record BattleSettlementRewardView(string DisplayName);

public sealed record BattleSettlementInventoryRewardView(InventoryEntry Entry)
	: BattleSettlementRewardView(Entry.Definition.Name);

public sealed record BattleSettlementSkillFragmentRewardView(
	string DisplayName,
	SkillFragmentKind Kind,
	string SkillId,
	int Quantity) : BattleSettlementRewardView(DisplayName);
