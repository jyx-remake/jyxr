using Game.Core.Definitions;
using Game.Core.Persistence;

namespace Game.Core.Model;

public sealed record QuestTarget(string? MapId, string? LocationId, string? StoryId)
{
    public static QuestTarget? From(QuestDestination origin) =>
        origin.MapId is null && origin.StoryId is null ? null : new(origin.MapId, origin.LocationId, origin.StoryId);
}

public sealed record QuestProgress(string Text, int Current, int Target, QuestTarget? Destination)
{
    public bool Done => Current >= Target;
}

public sealed record QuestEntry(
    string Id, string StageId, QuestCategory Category, QuestStatus Status,
    string Title, string Description, string Text, string? Clue,
    IReadOnlyList<QuestProgress> Objectives, ClockRecord? Deadline,
    QuestTarget? Destination, bool Tracked, bool DueSoon, IReadOnlyList<string> Hints)
{
    public string? MapId => Destination?.MapId;
    public string? LocationId => Destination?.LocationId;
    public bool InBook { get; init; } = true;
    private bool HasDirections => Status is QuestStatus.Active or QuestStatus.Available;
    public bool CanTrack => InBook && HasDirections;

    public IEnumerable<(QuestTarget Target, string Text)> Directions()
    {
        if (!HasDirections) yield break;
        if (Objectives.Count == 0 && Destination is not null) yield return (Destination, Text);
        foreach (var objective in Objectives)
            if (!objective.Done && (objective.Destination ?? Destination) is { } target)
                yield return (target, objective.Text);
    }

    public string Progress => Objectives.Count switch
    {
        0 => "",
        1 when Objectives[0].Target > 1 => $"{Objectives[0].Current}/{Objectives[0].Target}",
        _ => $"{Objectives.Count(x => x.Done)}/{Objectives.Count}",
    };
}

// Explicit stages are author-owned. Conditional stages are a read-only view of existing facts.
public sealed class QuestBook
{
    private readonly Dictionary<string, string> _stages = new(StringComparer.Ordinal);
    private readonly HashSet<string> _tracked = new(StringComparer.Ordinal);
    private static readonly ExpressionEvaluator Evaluator = new();

    public void Select(QuestDefinition definition, string? stageId)
    {
        if (stageId is null)
            _stages.Remove(definition.Id);
        else if (definition.Stages.Any(s => s.Id == stageId))
            _stages[definition.Id] = stageId;
        else
            throw new InvalidOperationException($"Quest '{definition.Id}' has no stage '{stageId}'.");
    }

    public void StopTracking(string questId) => _tracked.Remove(questId);
    public string? SelectedStageId(string questId) => _stages.GetValueOrDefault(questId);

    public void Track(QuestEntry entry, bool tracked)
    {
        if (!tracked) StopTracking(entry.Id);
        else if (entry.CanTrack) _tracked.Add(entry.Id);
        else throw new InvalidOperationException("只能追踪可接取或进行中的任务。");
    }

    public QuestStage? Resolve(QuestDefinition definition, ExpressionEnvironment environment)
    {
        if (SelectedStageId(definition.Id) is { } selected &&
            definition.Stages.FirstOrDefault(stage => stage.Id == selected) is { } explicitStage)
            return explicitStage;

        return definition.Stages.FirstOrDefault(stage => stage.When is not null &&
            Evaluator.EvaluateBoolean(stage.When, environment, definition.Id));
    }

    public static int ProgressOf(QuestDefinition definition, QuestObjective objective, ExpressionEnvironment environment)
    {
        if (objective.Count is { } count)
        {
            var value = Evaluator.Evaluate(count, environment).AsNumber(definition.Id);
            return (int)Math.Clamp(value, 0, objective.Target);
        }
        return Evaluator.EvaluateBoolean(objective.Done!, environment, definition.Id) ? 1 : 0;
    }

    public QuestEntry? Read(QuestDefinition definition, ExpressionEnvironment environment,
        IReadOnlyDictionary<string, StoryTimeKeyState> timeKeys, ClockState clock)
    {
        var stage = Resolve(definition, environment);
        if (stage is null) return null;
        var category = stage.Category ?? definition.Category;
        // Older packages filed leads under their own tab.
        var status = category == QuestCategory.Rumor && stage.Status == QuestStatus.Active
            ? QuestStatus.Rumor : stage.Status;
        if (category == QuestCategory.Rumor)
            category = definition.Category == QuestCategory.Rumor ? QuestCategory.Side : definition.Category;
        bool active = status is QuestStatus.Active or QuestStatus.Available;
        var objectives = stage.Objectives.Select(objective =>
        {
            var current = ProgressOf(definition, objective, environment);

            string text = current >= objective.Target ? objective.DoneText ?? objective.Text : objective.Text;
            return new QuestProgress(text, current, objective.Target, active ? QuestTarget.From(objective) : null);
        }).ToArray();
        var deadline = active && stage.TimeKey is { } key ? timeKeys.GetValueOrDefault(key)?.DeadlineAt : null;
        var dueSoon = deadline is not null && clock.SlotsUntil(deadline) is >= 0 and <= ClockState.TimeSlotsPerDay;
        var hints = stage.Hints.Where(h => h.When is null || Evaluator.EvaluateBoolean(h.When, environment, definition.Id))
            .Select(h => h.Text).ToArray();
        return new QuestEntry(definition.Id, stage.Id, category, status,
            stage.Title ?? definition.Title, stage.Description ?? definition.Description, stage.Text, stage.Clue,
            objectives, deadline, active ? QuestTarget.From(stage) : null,
            active && stage.InBook && _tracked.Contains(definition.Id), dueSoon, hints)
            { InBook = stage.InBook };
    }

    internal QuestBookRecord? ToRecord() => _stages.Count == 0 && _tracked.Count == 0 ? null :
        new(new Dictionary<string, string>(_stages, StringComparer.Ordinal), _tracked.Order(StringComparer.Ordinal).ToArray());

    internal static QuestBook Restore(QuestBookRecord? record)
    {
        var book = new QuestBook();
        if (record is null) return book;
        foreach (var (id, stage) in record.Stages)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(id);
            ArgumentException.ThrowIfNullOrWhiteSpace(stage);
            book._stages.Add(id, stage);
        }
        foreach (var id in record.Tracked)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(id);
            book._tracked.Add(id);
        }
        return book;
    }
}
