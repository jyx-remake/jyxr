using System.Text.Json.Serialization;
using Game.Core.Story;

namespace Game.Core.Persistence;

public sealed record StoryStateRecord(
    IReadOnlyDictionary<string, StoryVariableRecord> Variables,
    IReadOnlyList<string> CompletedStoryIds,
    string? LastStoryId,
    IReadOnlyList<StoryTimeKeyRecord>? TimeKeys = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    QuestBookRecord? Quests = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<FieldRecord>? Fields = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<ModStateRecord>? ModStates = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyDictionary<string, int>? CompletedStoryCounts = null);

public sealed record ModStateRecord(string Id, int Version, System.Text.Json.JsonElement Data);

public sealed record FieldRecord(string Id, string Target, string TargetId, StoryVariableRecord Value, int Version = 1);

public sealed record QuestBookRecord(
    IReadOnlyDictionary<string, string> Stages,
    IReadOnlyList<string> Tracked);

public sealed record StoryTimeKeyRecord(
    string Key,
    ClockRecord StartedAt,
    int LimitDays,
    ClockRecord DeadlineAt,
    string TargetStoryId);

public sealed record StoryVariableRecord(
    ExpressionValueKind Kind,
    bool Boolean,
    double Number,
    string? Text,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<StoryVariableRecord>? List = null)
{
    public static StoryVariableRecord FromExpressionValue(ExpressionValue value) =>
        new(
            value.Kind,
            value.Boolean,
            value.Number,
            value.Text,
            value.List?.Select(FromExpressionValue).ToList());

    public ExpressionValue ToExpressionValue() => Kind switch
    {
        ExpressionValueKind.Boolean => ExpressionValue.FromBoolean(Boolean),
        ExpressionValueKind.Number => ExpressionValue.FromNumber(Number),
        ExpressionValueKind.String => ExpressionValue.FromString(Text ?? string.Empty),
        ExpressionValueKind.List => ExpressionValue.FromList((List ?? []).Select(static item => item.ToExpressionValue()).ToList()),
        _ => throw new InvalidOperationException($"Unsupported story variable kind '{Kind}'."),
    };
}
