using Game.Application;
using Game.Core.Model;
using Game.Core.Story;
using Game.Godot.UI;

namespace Game.Godot.Story;

public sealed partial class GodotStoryRuntimeHost : IRuntimeHost, ISpecialBattleRuntimeHost, IApplicationRuntimeHost, IMiniGameRuntimeHost
{
	public ValueTask DialogueAsync(DialogueContext dialogue, CancellationToken cancellationToken) =>
		new(UIRoot.Instance.ShowDialogueAsync(dialogue, cancellationToken));

	public async ValueTask<int> ChooseOptionAsync(ChoiceContext choice, CancellationToken cancellationToken)
	{
		var visibleIndex = await UIRoot.Instance.ShowChoicesAsync(
			choice.PromptSpeaker,
			choice.PromptText,
			choice.Options.Select(static option => option.Text).ToArray(),
			choice.Style,
			cancellationToken, choice.VoiceId);
		return choice.Options[visibleIndex].Index;
	}

	public async ValueTask<int?> SelectOptionAsync(OptionSelectionRequest request, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(request);
		if (request.AllowCancel)
		{
			return await UIRoot.Instance.ShowCancelableChoicesAsync(
				request.PromptSpeaker,
				request.PromptText,
				request.Options,
				request.Style,
				cancellationToken);
		}

		return await UIRoot.Instance.ShowChoicesAsync(
			request.PromptSpeaker,
			request.PromptText,
			request.Options,
			request.Style,
			cancellationToken);
	}

	public async ValueTask<global::Game.Core.Model.Character.CharacterInstance?> SelectPartyMemberAsync(
		PartyMemberSelectionRequest request,
		CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(request);
		return await UIRoot.Instance.ShowPartyMemberSelectionPanelAsync(request, cancellationToken);
	}

	public async ValueTask<InventoryEntry?> SelectInventoryEntryAsync(
		InventoryEntrySelectionRequest request,
		CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(request);
		return await UIRoot.Instance.ShowInventoryEntrySelectionPanelAsync(request, cancellationToken);
	}

	public async ValueTask<string?> PromptTextAsync(
		TextInputRequest request,
		CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(request);
		return await UIRoot.Instance.ShowTextInputPanelAsync(request, cancellationToken);
	}

	public async ValueTask<int?> PromptIntegerAsync(
		IntegerInputRequest request,
		CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(request);
		return await UIRoot.Instance.ShowIntegerInputPanelAsync(request, cancellationToken);
	}

	public async ValueTask<BattleOutcome> ResolveBattleAsync(BattleContext battle, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(battle);
		var selectedCharacterIds = await UIRoot.Instance.ShowCombatantSelectPanelAsync(battle.BattleId, cancellationToken);
		cancellationToken.ThrowIfCancellationRequested();
		var isWin = await UIRoot.Instance.ShowBattleScreenAsync(
			new OrdinaryBattleRequest(battle.BattleId, selectedCharacterIds.ToArray()),
			cancellationToken);
		return isWin ? BattleOutcome.Win : BattleOutcome.Lose;
	}

	public async ValueTask<InventoryEntry?> SelectRefinementEquipmentAsync(
		IReadOnlyList<InventoryEntry> entries,
		CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(entries);
		return await UIRoot.Instance.ShowRefinementEquipmentSelectionPanelAsync(entries, cancellationToken);
	}

	public async ValueTask<IReadOnlyList<string>> SelectCombatantsAsync(
		CombatantSelectionRequest request,
		CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(request);
		return await UIRoot.Instance.ShowCombatantSelectPanelAsync(
			request.BattleId,
			request.ForbiddenCharacterIds,
			cancellationToken);
	}

	public async ValueTask<bool> RunBattleAsync(
		SpecialBattleRequest request,
		CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(request);
		return await UIRoot.Instance.ShowBattleScreenAsync(request, cancellationToken);
	}

	public ValueTask<int> RunLightnessTrainingAsync(CancellationToken cancellationToken) =>
		new(UIRoot.Instance.ShowLightnessTrainingScreenAsync(cancellationToken));

	public ValueTask<(int Score, IReadOnlyDictionary<string, int> ItemCounts)> RunStrengthTrainingAsync(
		IReadOnlyList<string> itemIds,
		CancellationToken cancellationToken) =>
		new(UIRoot.Instance.ShowStrengthTrainingScreenAsync(itemIds, cancellationToken));

	public ValueTask PlayEffectAsync(string effectId, CancellationToken cancellationToken) => ExecuteEffectAsync(effectId);

}
