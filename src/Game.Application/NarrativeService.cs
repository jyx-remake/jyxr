using Game.Core.Definitions;
using Game.Core.Model;

namespace Game.Application;

/// <summary>Commits a single history for the journal, quest details and biographies.</summary>
public sealed class NarrativeService
{
    private readonly GameSession _session;
    private readonly List<JournalEntry> _notes = [];
    private Dictionary<string, string> _companions = [];

    internal NarrativeService(GameSession session)
    {
        _session = session;
        Reset();
        session.Events.SubscribeAll(OnEvent);
    }

    internal void Reset()
    {
        _notes.Clear();
        _companions = Companions();
    }

    private Dictionary<string, string> Companions() => _session.State.Party.GetActiveMembers()
        .Where(c => c.Id != Party.HeroCharacterId).ToDictionary(c => c.Id, c => c.Name, StringComparer.Ordinal);

    public void Note(string text, IReadOnlyList<string> characterIds)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        foreach (var id in characterIds)
            if (!_session.ContentRepository.TryGetCharacter(id, out _) && !_session.State.Party.ContainsCharacter(id))
                throw new InvalidOperationException($"Unknown journal character '{id}'.");
        _notes.Add(new(_session.State.Clock.ToRecord(), text,
            new(JournalKind.Note, Participants(characterIds))));
        if (_session.Execution.CanSave) Commit();
    }

    private static string[] Participants(IEnumerable<string> ids) =>
        ids.Append(Party.HeroCharacterId).Distinct(StringComparer.Ordinal).ToArray();

    private void OnEvent(ISessionEvent change)
    {
        if (change is StoryStateChangedEvent or MapChangedEvent or MapReturnedEvent
            or ClockChangedEvent or InventoryChangedEvent or CurrencyChangedEvent or PartyChangedEvent
            or CharacterChangedEvent or CharacterLeveledUpEvent or AdventureStateChangedEvent or ProfileChangedEvent
            or ModFieldsChangedEvent)
            Commit();
    }

    internal void Commit()
    {
        if (!_session.Execution.CanSave || _session.SaveGameService.IsRestoring) return;
        var state = _session.State;
        var journal = state.Journal;
        var before = journal.Entries.Count;
        foreach (var note in _notes) journal.Append(note);
        _notes.Clear();

        var companions = Companions();
        foreach (var (id, name) in companions)
            if (!_companions.ContainsKey(id)) RecordCompanion(id, $"与{name}结伴同行。");
        foreach (var (id, name) in _companions)
            if (!companions.ContainsKey(id)) RecordCompanion(id, $"与{name}分别。");
        _companions = companions;

        var updates = new List<string>();
        var changed = _session.Quests.Refresh((definition, old, current) =>
        {
            RecordProgress(state, definition, old, current);
            updates.Add(current.DueSoon && old?.DueSoon != true ? $"{current.Title}（约期将至）" : current.Title);
        });

        // Subscribers may load another save synchronously. Never announce this branch on its replacement.
        if (changed) _session.Events.Publish(new QuestBookChangedEvent());
        if (journal.Entries.Count != before && ReferenceEquals(_session.State, state))
            _session.Events.Publish(new JournalChangedEvent());
        if (updates.Count > 0 && ReferenceEquals(_session.State, state))
        {
            var message = updates.Count == 1 ? $"江湖簿更新 · {updates[0]}" : $"江湖簿更新 · {updates.Count} 条";
            _session.Events.Publish(new ToastRequestedEvent(message));
        }

        void RecordCompanion(string id, string text) => journal.Append(new JournalEntry(state.Clock.ToRecord(),
            text, new(JournalKind.Companion, [Party.HeroCharacterId, id])));
    }

    private void RecordProgress(GameState state, QuestDefinition quest, QuestEntry? old, QuestEntry current)
    {
        var stage = quest.Stages.First(s => s.Id == current.StageId);
        var people = Participants(quest.CharacterIds.Concat(stage.CharacterIds));
        var now = state.Clock.ToRecord();
        void Record(JournalKind kind, string text, string? objective = null) =>
            state.Journal.Append(new JournalEntry(now, text,
                new(kind, people, quest.Id, stage.Id, objective, stage.InJournal)));

        if (old is not null && old.StageId != current.StageId)
        {
            var previous = quest.Stages.First(s => s.Id == old.StageId);
            foreach (var (index, objective) in previous.Objectives.Index())
            {
                if (objective.JournalText is null || old.Objectives[index].Done ||
                    !_session.Quests.IsDone(quest, objective)) continue;
                state.Journal.Append(new JournalEntry(now, objective.JournalText,
                    new(JournalKind.Objective, Participants(quest.CharacterIds.Concat(previous.CharacterIds)),
                        quest.Id, previous.Id, objective.Id, previous.InJournal)));
            }
        }
        if (old?.StageId != current.StageId)
            Record(JournalKind.Stage, stage.JournalText ?? current.Text);
        foreach (var (index, objective) in stage.Objectives.Index())
        {
            if (objective.JournalText is { } text && current.Objectives[index].Done &&
                (old?.StageId != current.StageId || !old.Objectives[index].Done))
                Record(JournalKind.Objective, text, objective.Id);
        }
        if (current.Deadline is { } due && due != old?.Deadline)
            Record(JournalKind.Deadline, $"约期定在{ClockFormatter.FormatDateTimeCn(ClockState.Restore(due))}。");
    }
}
