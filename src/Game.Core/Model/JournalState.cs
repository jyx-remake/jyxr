using Game.Core.Persistence;

namespace Game.Core.Model;

public enum JournalKind { Note, Stage, Objective, Companion, Deadline }

public sealed record JournalLink(
    JournalKind Kind,
    IReadOnlyList<string> CharacterIds,
    string? QuestId = null,
    string? StageId = null,
    string? ObjectiveId = null,
    bool InJournal = true);

public sealed class JournalState
{
    private readonly List<JournalEntry> _entries = [];
    private readonly HashSet<(string Quest, string Stage, string? Objective)> _milestones = [];

    public IReadOnlyList<JournalEntry> Entries => _entries;
    public IEnumerable<JournalEntry> Timeline => _entries.Where(e => e.Link?.InJournal != false);
    public IEnumerable<JournalEntry> ForQuest(string id) => _entries.Where(e => e.Link?.QuestId == id);
    public IEnumerable<JournalEntry> ForCharacter(string id) =>
        _entries.Where(e => e.Link is null ? id == Party.HeroCharacterId : e.Link.CharacterIds.Contains(id, StringComparer.Ordinal));

    public static JournalState Restore(JournalRecord? record)
    {
        var state = new JournalState();
        if (record is null)
        {
            return state;
        }

        foreach (var entry in record.Entries)
        {
            state.Append(JournalEntry.Restore(entry));
        }

        return state;
    }

    public void Append(ClockState clock, string text)
    {
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentException.ThrowIfNullOrWhiteSpace(text);

        Append(JournalEntry.FromClock(clock, text));
    }

    public void Append(JournalEntry entry)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entry.Text);
        if (entry.Link is { Kind: JournalKind.Stage or JournalKind.Objective, QuestId: { } quest, StageId: { } stage } link
            && !_milestones.Add((quest, stage, link.ObjectiveId))) return;
        _entries.Add(entry);
    }

    public JournalRecord ToRecord() =>
        new(_entries.Select(static entry => entry.ToRecord()).ToArray());
}

public sealed record JournalEntry(
    ClockRecord Timestamp,
    string Text,
    JournalLink? Link = null)
{
    public static JournalEntry FromClock(ClockState clock, string text)
    {
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentException.ThrowIfNullOrWhiteSpace(text);

        return new JournalEntry(new ClockRecord(clock.Year, clock.Month, clock.Day, clock.TimeSlot), text);
    }

    public static JournalEntry Restore(JournalEntryRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(record.Timestamp);
        ArgumentException.ThrowIfNullOrWhiteSpace(record.Text);

        return new JournalEntry(record.Timestamp, record.Text, record.Link);
    }

    public JournalEntryRecord ToRecord() => new(Timestamp, Text, Link);
}
