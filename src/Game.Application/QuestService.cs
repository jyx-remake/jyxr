using Game.Core.Definitions;
using Game.Core.Model;

namespace Game.Application;

/// <summary>Queries see the current branch immediately. The HUD sees only committed results.</summary>
public sealed class QuestService
{
    private readonly GameSession _session;
    private readonly GameExpressionEnvironment _expressions;
    private readonly IReadOnlyDictionary<string, QuestDefinition> _definitions;
    private Dictionary<string, QuestEntry> _published = new(StringComparer.Ordinal);
    private readonly HashSet<string> _reported = new(StringComparer.Ordinal);

    internal QuestService(GameSession session)
    {
        _session = session;
        _definitions = session.ContentRepository.GetQuests();
        Markers = new MapMarkerResolver(session.ContentRepository);
        _expressions = new GameExpressionEnvironment(session);
        if (_definitions.Count == 0) return;
        ValidateExpressions(_expressions.Create().Functions);
        Reset();
    }

    public IReadOnlyCollection<QuestEntry> Entries { get; private set; } = [];
    public MapMarkerResolver Markers { get; }

    public string? HistoricalTitle(JournalEntry entry)
    {
        if (entry.Link is not { QuestId: { } id, StageId: { } stageId } ||
            !_definitions.TryGetValue(id, out var quest)) return null;
        var stage = quest.Stages.FirstOrDefault(s => s.Id == stageId);
        return stage is null ? null : stage.Title ?? quest.Title;
    }

    public bool IsStage(string questId, string stageId) =>
        _definitions.TryGetValue(questId, out var definition) &&
        _session.State.Story.Quests.Resolve(definition, _expressions.Create())?.Id == stageId;

    public void Select(string questId, string? stageId)
    {
        if (!_definitions.TryGetValue(questId, out var definition))
            throw new InvalidOperationException($"Unknown quest '{questId}'.");
        _session.State.Story.Quests.Select(definition, stageId);
        _session.Events.Publish(new StoryStateChangedEvent());
    }

    internal void TrackFromStory(string id)
    {
        if (!_definitions.TryGetValue(id, out var definition))
            throw new InvalidOperationException($"Unknown quest '{id}'.");
        var state = _session.State;
        var entry = state.Story.Quests.Read(definition, _expressions.Create(), state.Story.TimeKeys, state.Clock);
        if (entry is not { InBook: true, CanTrack: true })
            throw new InvalidOperationException($"Quest '{id}' cannot be tracked at this stage.");
        state.Story.Quests.Track(entry, true);
        _session.Events.Publish(new StoryStateChangedEvent());
    }

    public void Track(string id, bool tracked)
    {
        if (!_session.Execution.CanSave || !_published.TryGetValue(id, out var entry) || !entry.InBook) return;
        _session.State.Story.Quests.Track(entry, tracked);
        _session.Narrative.Commit();
    }

    internal void Reset()
    {
        _reported.Clear();
        foreach (var quest in _definitions.Values)
        {
            if (_session.State.Story.Quests.SelectedStageId(quest.Id) is { } stage &&
                quest.Stages.All(s => s.Id != stage))
                _session.DiagnosticLogger.Warning($"Quest '{quest.Id}' lost stage '{stage}'. Using conditions.");
        }
        Publish(Project());
    }

    private void Publish(Dictionary<string, QuestEntry> next)
    {
        _published = next;
        Entries = next.Values.Where(entry => entry.InBook).ToArray();
        Markers.Update(next.Values);
    }

    private Dictionary<string, QuestEntry> Project(List<string>? inactive = null)
    {
        var result = new Dictionary<string, QuestEntry>(StringComparer.Ordinal);
        if (_definitions.Count == 0) return result;
        var story = _session.State.Story;
        var environment = _expressions.Create();
        foreach (var definition in _definitions.Values)
        {
            try
            {
                var entry = story.Quests.Read(definition, environment, story.TimeKeys, _session.State.Clock);
                if (entry?.CanTrack != true) inactive?.Add(definition.Id);
                if (entry is not null) result.Add(entry.Id, entry);
            }
            catch (Exception error) when (error is ExpressionException or InvalidOperationException or ArgumentException)
            {
                // One bad MOD condition must not block the map or suppress unrelated quests.
                if (_reported.Add(definition.Id))
                    _session.DiagnosticLogger.Warning($"Quest '{definition.Id}' could not be evaluated: {error.Message}");
            }
        }
        return result;
    }

    internal bool IsDone(QuestDefinition quest, QuestObjective objective)
    {
        try
        {
            return QuestBook.ProgressOf(quest, objective, _expressions.Create()) >= objective.Target;
        }
        catch (Exception error) when (error is ExpressionException or InvalidOperationException or ArgumentException)
        {
            // An outgoing stage may depend on a party member or variable that just disappeared.
            _session.DiagnosticLogger.Warning($"Quest '{quest.Id}' objective '{objective.Id}': {error.Message}");
            return false;
        }
    }

    internal bool Refresh(Action<QuestDefinition, QuestEntry?, QuestEntry> onProgress)
    {
        if (_definitions.Count == 0) return false;
        var inactive = new List<string>();
        var next = Project(inactive);
        foreach (var id in inactive) _session.State.Story.Quests.StopTracking(id);
        bool dirty = next.Count != _published.Count;
        foreach (var current in next.Values)
        {
            _published.TryGetValue(current.Id, out var old);
            if (old is not null && old.Objectives.SequenceEqual(current.Objectives) &&
                old.Hints.SequenceEqual(current.Hints) &&
                (old with { Objectives = current.Objectives, Hints = current.Hints, Tracked = current.Tracked }) == current)
            {
                dirty |= old.Tracked != current.Tracked;
                continue;
            }
            dirty = true;
            if (current.InBook)
                onProgress(_definitions[current.Id], old is { InBook: true } ? old : null, current);
        }
        if (dirty) Publish(next);
        return dirty;
    }

    private void ValidateExpressions(ExpressionFunctionRegistry functions)
    {
        var analyzer = new ExpressionAnalyzer();
        foreach (var quest in _definitions.Values)
        foreach (var stage in quest.Stages)
        {
            void Validate(ParsedExpression? expression, ExpressionValueKind kind)
            {
                if (expression is null) return;
                var error = analyzer.Analyze(expression.Root, functions, expectedKind: kind)
                    .FirstOrDefault(d => d.Severity == ExpressionDiagnosticSeverity.Error);
                if (error is not null)
                    throw new InvalidOperationException($"Quest '{quest.Id}/{stage.Id}' expression '{expression.Source}': {error.Message}");
            }
            Validate(stage.When, ExpressionValueKind.Boolean);
            foreach (var hint in stage.Hints) Validate(hint.When, ExpressionValueKind.Boolean);
            foreach (var goal in stage.Objectives)
            {
                Validate(goal.Done, ExpressionValueKind.Boolean);
                Validate(goal.Count, ExpressionValueKind.Number);
            }
        }
    }
}
