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
        _expressions = new GameExpressionEnvironment(session);
        if (_definitions.Count == 0) return;
        ValidateExpressions(_expressions.Create().Functions);
        Reset();
        session.Events.SubscribeAll(OnEvent);
    }

    public IReadOnlyCollection<QuestEntry> Entries => _published.Values;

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

    public void Track(string id, bool tracked)
    {
        if (!_session.Execution.CanSave || !_published.TryGetValue(id, out var entry)) return;
        _session.State.Story.Quests.Track(entry, tracked);
        Refresh();
    }

    public bool Marks(string mapId, MapLocationDefinition location, MapEventDefinition? mapEvent)
    {
        if (mapEvent is null) return false;
        var action = mapEvent.Action.Root;
        foreach (var entry in Entries)
        {
            if (!entry.Tracked || entry.MapId is null) continue;
            if (entry.MapId == mapId && entry.LocationId == location.Id) return true;
            if (action.Name is "map" or "set_map" or "tutorial" &&
                action.Arguments.FirstOrDefault() is LiteralExpressionSyntax { Value.Kind: ExpressionValueKind.String } target &&
                target.Value.Text == entry.MapId) return true;
        }
        return false;
    }

    internal void Reset()
    {
        _reported.Clear();
        _published = Project();
    }

    private void OnEvent(ISessionEvent change)
    {
        if (_session.Execution.CanSave && change is StoryStateChangedEvent or MapChangedEvent or MapReturnedEvent
            or ClockChangedEvent or InventoryChangedEvent or CurrencyChangedEvent or PartyChangedEvent
            or CharacterChangedEvent or CharacterLeveledUpEvent or AdventureStateChangedEvent or ProfileChangedEvent
            or ModFieldsChangedEvent)
            Refresh();
    }

    private Dictionary<string, QuestEntry> Project()
    {
        var result = new Dictionary<string, QuestEntry>(StringComparer.Ordinal);
        if (_definitions.Count == 0) return result;
        var story = _session.State.Story;
        var environment = _expressions.Create();
        foreach (var definition in _definitions.Values)
        {
            try
            {
                if (story.Quests.Read(definition, environment, story.TimeKeys, _session.State.Clock) is { } entry)
                    result.Add(entry.Id, entry);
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

    internal void Refresh()
    {
        if (_definitions.Count == 0 || !_session.Execution.CanSave) return;
        var next = Project();
        var changed = new List<string>();
        bool dirty = next.Count != _published.Count;
        foreach (var current in next.Values)
        {
            _published.TryGetValue(current.Id, out var old);
            if (old is not null && old.StageId == current.StageId && old.Deadline == current.Deadline &&
                old.DueSoon == current.DueSoon &&
                old.Objectives.SequenceEqual(current.Objectives))
            {
                dirty |= old.Tracked != current.Tracked;
                continue;
            }
            dirty = true;
            if (old is { Tracked: true } && current.Status != QuestStatus.Active)
                _session.State.Story.Quests.Track(current, false);
            changed.Add(current.DueSoon && old?.DueSoon != true ? $"{current.Title}（约期将至）" : current.Title);
        }
        if (!dirty) return;
        _published = next;
        var state = _session.State;
        _session.Events.Publish(new QuestBookChangedEvent());
        if (changed.Count > 0 && ReferenceEquals(_session.State, state))
        {
            var message = changed.Count == 1 ? $"江湖簿更新 · {changed[0]}" : $"江湖簿更新 · {changed.Count} 条";
            _session.Events.Publish(new ToastRequestedEvent(message));
        }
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
            foreach (var goal in stage.Objectives)
            {
                Validate(goal.Done, ExpressionValueKind.Boolean);
                Validate(goal.Count, ExpressionValueKind.Number);
            }
        }
    }
}
