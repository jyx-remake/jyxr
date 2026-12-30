using Game.Core.Model;
using Game.Core.Model.Character;

namespace Game.Core.Story;

public interface IRuntimeHost
{
    ValueTask DialogueAsync(DialogueContext dialogue, CancellationToken cancellationToken);

    /// <returns>The <see cref="ChoiceOptionView.Index"/> of the selected visible option.</returns>
    ValueTask<int> ChooseOptionAsync(ChoiceContext choice, CancellationToken cancellationToken);

    async ValueTask<int?> SelectOptionAsync(OptionSelectionRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.AllowCancel)
        {
            throw new NotSupportedException("Cancelable option selection is not supported by this runtime host.");
        }

        return await ChooseOptionAsync(
            new ChoiceContext(
                request.PromptSpeaker ?? string.Empty,
                request.PromptText,
                request.Options.Select(static (text, index) => new ChoiceOptionView(index, text)).ToArray(),
                request.Style),
            cancellationToken);
    }

    ValueTask<CharacterInstance?> SelectPartyMemberAsync(
        PartyMemberSelectionRequest request,
        CancellationToken cancellationToken) =>
        ValueTask.FromException<CharacterInstance?>(
            new NotSupportedException("Party member selection is not supported by this runtime host."));

    ValueTask<InventoryEntry?> SelectInventoryEntryAsync(
        InventoryEntrySelectionRequest request,
        CancellationToken cancellationToken) =>
        ValueTask.FromException<InventoryEntry?>(
            new NotSupportedException("Inventory entry selection is not supported by this runtime host."));

    ValueTask<string?> PromptTextAsync(
        TextInputRequest request,
        CancellationToken cancellationToken) =>
        ValueTask.FromException<string?>(
            new NotSupportedException("Text input is not supported by this runtime host."));

    ValueTask<int?> PromptIntegerAsync(
        IntegerInputRequest request,
        CancellationToken cancellationToken) =>
        ValueTask.FromException<int?>(
            new NotSupportedException("Integer input is not supported by this runtime host."));

    ValueTask<BattleOutcome> ResolveBattleAsync(BattleContext battle, CancellationToken cancellationToken);

    ValueTask PlayEffectAsync(string effectId, CancellationToken cancellationToken) => ValueTask.CompletedTask;

    ValueTask GameOverAsync(CancellationToken cancellationToken) => ValueTask.CompletedTask;

    ValueTask GameCompleteAsync(CancellationToken cancellationToken) => ValueTask.CompletedTask;

    ValueTask MainMenuAsync(CancellationToken cancellationToken) => ValueTask.CompletedTask;
}

public interface IStoryRuntimeContext : IRuntimeHost
{
    bool IsExecutionActive { get; }

    ExpressionEnvironment ExpressionEnvironment { get; }

    ValueTask<StoryCommandResult> ExecuteCommandAsync(
        string name,
        IReadOnlyList<ExpressionValue> args,
        CancellationToken cancellationToken);

    ValueTask AssignVariableAsync(
        string name,
        ExpressionValue value,
        CancellationToken cancellationToken);

    ValueTask<bool> DeleteVariableAsync(
        string name,
        CancellationToken cancellationToken);
}
