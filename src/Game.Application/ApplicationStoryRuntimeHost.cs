using Game.Core.Model;
using Game.Core.Story;

namespace Game.Application;

internal sealed class ApplicationStoryRuntimeHost : IStoryRuntimeContext
{
    private readonly GameSession _session;
    private readonly GameState _executionState;
    private readonly IRuntimeHost _externalHost;
    private readonly StoryTextInterpolator _textInterpolator;
    private readonly StoryCommandDispatcher _commandDispatcher;

    public ApplicationStoryRuntimeHost(
        GameSession session,
        GameState executionState,
        IRuntimeHost externalHost,
        StoryCommandDispatcher commandDispatcher,
        StoryTextInterpolator textInterpolator,
        ExpressionEnvironment expressionEnvironment)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _executionState = executionState ?? throw new ArgumentNullException(nameof(executionState));
        _externalHost = externalHost ?? throw new ArgumentNullException(nameof(externalHost));
        _commandDispatcher = commandDispatcher ?? throw new ArgumentNullException(nameof(commandDispatcher));
        _textInterpolator = textInterpolator ?? throw new ArgumentNullException(nameof(textInterpolator));
        ExpressionEnvironment = expressionEnvironment ?? throw new ArgumentNullException(nameof(expressionEnvironment));
    }

    public bool IsExecutionActive => ReferenceEquals(_session.State, _executionState) && !_session.Execution.IsTerminal;

    public ExpressionEnvironment ExpressionEnvironment { get; }

    public ValueTask<StoryCommandResult> ExecuteCommandAsync(
        string name,
        IReadOnlyList<ExpressionValue> args,
        CancellationToken cancellationToken) =>
        _commandDispatcher.ExecuteCommandAsync(name, args, cancellationToken);

    public ValueTask AssignVariableAsync(
        string name,
        ExpressionValue value,
        CancellationToken cancellationToken)
    {
        _commandDispatcher.VariableMutations.Assign(name, value);
        return ValueTask.CompletedTask;
    }

    public ValueTask<bool> DeleteVariableAsync(string name, CancellationToken cancellationToken) =>
        ValueTask.FromResult(_commandDispatcher.VariableMutations.Delete(name, "del"));

    public ValueTask DialogueAsync(DialogueContext dialogue, CancellationToken cancellationToken) =>
        _externalHost.DialogueAsync(
            dialogue with
            {
                Speaker = _textInterpolator.Interpolate(dialogue.Speaker),
                Text = _textInterpolator.Interpolate(dialogue.Text),
                VoiceId = dialogue.VoiceId ?? VoiceCatalog.LineId(dialogue.Speaker, dialogue.Text),
                NextPortrait = dialogue.NextPortrait is { } next
                    ? next with { Speaker = _textInterpolator.Interpolate(next.Speaker) }
                    : null
            },
            cancellationToken);

    public ValueTask<int> ChooseOptionAsync(ChoiceContext choice, CancellationToken cancellationToken) =>
        _externalHost.ChooseOptionAsync(
            new ChoiceContext(
                _textInterpolator.Interpolate(choice.PromptSpeaker),
                _textInterpolator.Interpolate(choice.PromptText),
                choice.Options.Select(option => new ChoiceOptionView(option.Index, _textInterpolator.Interpolate(option.Text))).ToArray(),
                choice.Style, choice.VoiceId ?? VoiceCatalog.LineId(choice.PromptSpeaker, choice.PromptText)),
            cancellationToken);

    public ValueTask<int?> SelectOptionAsync(OptionSelectionRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return _externalHost.SelectOptionAsync(
            request with
            {
                PromptSpeaker = request.PromptSpeaker is null ? null : _textInterpolator.Interpolate(request.PromptSpeaker),
                PromptText = _textInterpolator.Interpolate(request.PromptText),
                Options = request.Options.Select(_textInterpolator.Interpolate).ToArray(),
            },
            cancellationToken);
    }

    public ValueTask<Game.Core.Model.Character.CharacterInstance?> SelectPartyMemberAsync(
        PartyMemberSelectionRequest request,
        CancellationToken cancellationToken) =>
        _externalHost.SelectPartyMemberAsync(request, cancellationToken);

    public ValueTask<InventoryEntry?> SelectInventoryEntryAsync(
        InventoryEntrySelectionRequest request,
        CancellationToken cancellationToken) =>
        _externalHost.SelectInventoryEntryAsync(request, cancellationToken);

    public ValueTask<string?> PromptTextAsync(
        TextInputRequest request,
        CancellationToken cancellationToken) =>
        _externalHost.PromptTextAsync(request, cancellationToken);

    public ValueTask<int?> PromptIntegerAsync(
        IntegerInputRequest request,
        CancellationToken cancellationToken) =>
        _externalHost.PromptIntegerAsync(request, cancellationToken);

    public async ValueTask<BattleOutcome> ResolveBattleAsync(BattleContext battle, CancellationToken cancellationToken)
    {
        var outcome = await _externalHost.ResolveBattleAsync(battle, cancellationToken);
        if (IsExecutionActive && !cancellationToken.IsCancellationRequested)
            _session.Extensions.Notify("battle_ended", battle.BattleId, outcome == BattleOutcome.Win ? 1 : 0,
                outcome.ToString().ToLowerInvariant());
        return outcome;
    }

    public ValueTask PlayEffectAsync(string effectId, CancellationToken cancellationToken) =>
        _externalHost.PlayEffectAsync(effectId, cancellationToken);

    public async ValueTask GameOverAsync(CancellationToken cancellationToken) =>
        await _session.SessionFlowService.EndAsync(StoryOutcome.Defeated, _externalHost, cancellationToken);
}
