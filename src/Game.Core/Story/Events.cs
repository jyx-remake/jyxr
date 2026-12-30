using Game.Core.Model;
using Game.Core.Model.Character;

namespace Game.Core.Story;

public abstract record StoryEvent;

public sealed record StoryEndedEvent(StoryOutcome Outcome) : StoryEvent;

public sealed record SegmentStartedEvent(
    string SegmentId) : StoryEvent;

public sealed record SegmentCompletedEvent(
    string SegmentId) : StoryEvent;

public sealed record DialogueReadyEvent(
    DialogueContext Dialogue) : StoryEvent;

public sealed record CommandExecutedEvent(
    string Name,
    IReadOnlyList<ExpressionValue> Args) : StoryEvent;

public sealed record VariableAssignedEvent(
    string Name,
    ExpressionValue Value) : StoryEvent;

public sealed record VariableDeletedEvent(
    string Name) : StoryEvent;

public sealed record ChoiceOfferedEvent(
    ChoiceContext Choice) : StoryEvent;

public sealed record ChoiceResolvedEvent(
    ChoiceContext Choice,
    int SelectedIndex) : StoryEvent;

public sealed record BattleStartedEvent(
    BattleContext Battle) : StoryEvent;

public sealed record BattleResolvedEvent(
    BattleContext Battle,
    BattleOutcome Outcome) : StoryEvent;

public sealed record JumpEvent(
    string Target) : StoryEvent;

public sealed record DialogueContext(
    string Speaker,
    string Text,
    string? VoiceId = null,
    string? Expression = null)
{
    public DialoguePortraitHint? NextPortrait { get; init; }
    public StorySceneHint? NextScene { get; init; }
}

public sealed record DialoguePortraitHint(string Speaker, string? Expression);

public enum StorySceneKind { Background, Map, Battle }

public sealed record StorySceneHint(StorySceneKind Kind, string Id)
{
    // Look ahead without evaluating expressions or stepping through control flow.
    public static StorySceneHint? FromCommand(ParsedCall? call)
    {
        if (call?.Root.Arguments is not [LiteralExpressionSyntax { Value.Text: { } id }, ..]) return null;
        return call.Root.Name switch
        {
            "background" => new(StorySceneKind.Background, id),
            "map" or "set_map" or "tutorial" => new(StorySceneKind.Map, id),
            "battle" => new(StorySceneKind.Battle, id),
            _ => null
        };
    }
}

public sealed record ChoiceContext(
    string PromptSpeaker,
    string PromptText,
    IReadOnlyList<ChoiceOptionView> Options,
    ChoiceStyle Style = ChoiceStyle.Regular,
    string? VoiceId = null);

/// <param name="Index">Opaque source option index that the host must return when this option is selected.</param>
/// <param name="Text">Option text presented to the player.</param>
public sealed record ChoiceOptionView(
    int Index,
    string Text);

public sealed record BattleContext(
    string BattleId,
    IReadOnlyList<BattleOutcome> AvailableOutcomes);

public sealed record OptionSelectionRequest(
    string PromptText,
    IReadOnlyList<string> Options,
    string? PromptSpeaker = null,
    ChoiceStyle Style = ChoiceStyle.Regular,
    bool AllowCancel = false);

public sealed record PartyMemberCandidate(
    CharacterInstance Character,
    bool IsEnabled = true,
    string DisabledReason = "");

public sealed record PartyMemberSelectionRequest(
    string Title,
    IReadOnlyList<PartyMemberCandidate> Candidates,
    string Hint = "");

public sealed record InventoryEntrySelectionRequest(
    string Title,
    IReadOnlyList<InventoryEntry> Entries,
    string Hint = "",
    string EmptyText = "没有符合条件的物品。",
    string ConfirmLabel = "选择");

public sealed record TextInputRequest(
    string PromptText,
    string DefaultValue = "",
    string PlaceholderText = "",
    bool AllowCancel = true,
    bool AllowEmpty = false);

public sealed record IntegerInputRequest(
    string PromptText,
    int DefaultValue = 1,
    int MinValue = int.MinValue,
    int MaxValue = int.MaxValue,
    bool AllowCancel = true);
