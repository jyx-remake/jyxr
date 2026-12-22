using Game.Core.Definitions;
using Game.Core.Persistence;

namespace Game.Core.Model;

public sealed record QuestProgress(string Text, int Current, int Target)
{
    public bool Done => Current >= Target;
}

public sealed record QuestEntry(
    string Id, string StageId, QuestCategory Category, QuestStatus Status,
    string Title, string Description, string Text, string? Clue,
    IReadOnlyList<QuestProgress> Objectives, ClockRecord? Deadline,
    string? MapId, string? LocationId, bool Tracked, bool DueSoon)
{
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

    public void Track(QuestEntry entry, bool tracked)
    {
        if (!tracked) _tracked.Remove(entry.Id);
        else if (entry.Status == QuestStatus.Active) _tracked.Add(entry.Id);
        else throw new InvalidOperationException("只能追踪进行中的任务。");
    }

    public QuestStage? Resolve(QuestDefinition definition, ExpressionEnvironment environment)
    {
        if (_stages.TryGetValue(definition.Id, out var selected))
            return definition.Stages.FirstOrDefault(stage => stage.Id == selected);

        return definition.Stages.FirstOrDefault(stage => stage.When is not null &&
            Evaluator.EvaluateBoolean(stage.When, environment, definition.Id));
    }

    public QuestEntry? Read(QuestDefinition definition, ExpressionEnvironment environment,
        IReadOnlyDictionary<string, StoryTimeKeyState> timeKeys, ClockState clock)
    {
        var stage = Resolve(definition, environment);
        if (stage is null) return null;
        bool active = stage.Status == QuestStatus.Active;
        var objectives = stage.Objectives.Select(objective =>
        {
            int current;
            if (objective.Count is { } count)
            {
                var value = Evaluator.Evaluate(count, environment).AsNumber(definition.Id);
                current = (int)Math.Clamp(value, 0, objective.Target);
            }
            else
            {
                current = Evaluator.EvaluateBoolean(objective.Done!, environment, definition.Id) ? 1 : 0;
            }

            string text = current >= objective.Target ? objective.DoneText ?? objective.Text : objective.Text;
            return new QuestProgress(text, current, objective.Target);
        }).ToArray();
        var deadline = active && stage.TimeKey is { } key ? timeKeys.GetValueOrDefault(key)?.DeadlineAt : null;
        var dueSoon = deadline is not null && clock.SlotsUntil(deadline) is >= 0 and <= ClockState.TimeSlotsPerDay;
        return new QuestEntry(definition.Id, stage.Id, stage.Category ?? definition.Category, stage.Status,
            stage.Title ?? definition.Title, stage.Description ?? definition.Description, stage.Text, stage.Clue,
            objectives, deadline, active ? stage.MapId : null, active ? stage.LocationId : null,
            active && _tracked.Contains(definition.Id), dueSoon);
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
