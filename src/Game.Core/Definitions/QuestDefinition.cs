using System.Text.Json.Serialization;
using Game.Core.Serialization;

namespace Game.Core.Definitions;

public enum QuestCategory { Main, Side, Sect, Encounter, Rumor }
public enum QuestStatus { Active, Available, Rumor, Completed, Missed, Failed, Declined }

public sealed record QuestDefinition
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public QuestCategory Category { get; init; } = QuestCategory.Side;
    public string Description { get; init; } = "";
    public IReadOnlyList<string> CharacterIds { get; init; } = [];
    public required IReadOnlyList<QuestStage> Stages { get; init; }
}

public abstract record QuestDestination
{
    public string? MapId { get; init; }
    public string? LocationId { get; init; }
    public string? StoryId { get; init; }
}

public sealed record QuestStage : QuestDestination
{
    public required string Id { get; init; }
    [JsonConverter(typeof(ParsedExpressionJsonConverter))]
    public ParsedExpression? When { get; init; }
    public QuestStatus Status { get; init; } = QuestStatus.Active;
    public QuestCategory? Category { get; init; }
    public string? Title { get; init; }
    public string? Description { get; init; }
    public required string Text { get; init; }
    public string? Clue { get; init; }
    public string? TimeKey { get; init; }
    public string? JournalText { get; init; }
    public bool InJournal { get; init; } = true;
    public bool InBook { get; init; } = true;
    public IReadOnlyList<string> CharacterIds { get; init; } = [];
    public IReadOnlyList<QuestHint> Hints { get; init; } = [];
    public IReadOnlyList<QuestObjective> Objectives { get; init; } = [];
}

public sealed record QuestHint
{
    public required string Text { get; init; }
    [JsonConverter(typeof(ParsedExpressionJsonConverter))]
    public ParsedExpression? When { get; init; }
}

public sealed record QuestObjective : QuestDestination
{
    public string? Id { get; init; }
    public string? JournalText { get; init; }
    public required string Text { get; init; }
    public string? DoneText { get; init; }
    [JsonConverter(typeof(ParsedExpressionJsonConverter))]
    public ParsedExpression? Done { get; init; }
    [JsonConverter(typeof(ParsedExpressionJsonConverter))]
    public ParsedExpression? Count { get; init; }
    public int Target { get; init; } = 1;
}
