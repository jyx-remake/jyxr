using Game.Core.Definitions;
using Game.Core.Model;

namespace Game.Presentation.Journal;

/// <summary>Selection follows a discovered quest across tabs without revealing hidden stages.</summary>
public sealed class JournalBrowser
{
    private const int PageSize = 20;
    private readonly HashSet<QuestStatus> _expanded = [];
    private string? _selected;
    private int _logPage;

    public QuestCategory? Page { get; private set; }
    public int LogPage => _logPage;
    public int LastPage { get; private set; }

    public static QuestCategory PageOf(QuestEntry entry) =>
        entry.Status == QuestStatus.Rumor ? QuestCategory.Rumor : entry.Category;

    public void OpenDefault(IEnumerable<QuestEntry> entries)
    {
        var first = entries.Where(e => e.CanTrack || e.Status == QuestStatus.Rumor)
            .OrderByDescending(e => e.Tracked).ThenBy(e => e.Status).ThenBy(PageOf)
            .ThenBy(e => e.Id, StringComparer.Ordinal).FirstOrDefault();
        Open(entries, first is null ? null : PageOf(first), first?.Id);
    }

    public void Open(IEnumerable<QuestEntry> entries, QuestCategory? page, string? id)
    {
        Page = page;
        _logPage = 0;
        var first = Rows(entries).OrderByDescending(e => e.Id == id).ThenBy(e => e.Status).FirstOrDefault();
        _selected = first?.Id;
        _expanded.Clear();
        if (first is not null) _expanded.Add(first.Status);
    }

    public void FollowSelection(IEnumerable<QuestEntry> entries)
    {
        if (_selected is null || entries.FirstOrDefault(e => e.Id == _selected) is not { } selected) return;
        Page = PageOf(selected);
        _expanded.Add(selected.Status);
    }

    public QuestEntry[] Rows(IEnumerable<QuestEntry> entries) => entries.Where(e => PageOf(e) == Page)
        .OrderByDescending(e => e.Tracked).ThenBy(e => e.Id, StringComparer.Ordinal).ToArray();

    public QuestEntry? Selected(IReadOnlyList<QuestEntry> rows)
    {
        var selected = rows.FirstOrDefault(e => e.Id == _selected && IsExpanded(e.Status))
            ?? rows.OrderBy(e => e.Status).FirstOrDefault(e => IsExpanded(e.Status));
        _selected = selected?.Id;
        return selected;
    }

    public void Select(string id) => _selected = id;
    public bool IsExpanded(QuestStatus status) => _expanded.Contains(status);
    public void Toggle(QuestStatus status)
    {
        if (!_expanded.Remove(status)) _expanded.Add(status);
    }

    public void TurnPage(int difference) => _logPage = Math.Clamp(_logPage + difference, 0, LastPage);

    public IEnumerable<JournalEntry> Timeline(JournalState journal)
    {
        LastPage = Math.Max(0, (journal.Timeline.Count() - 1) / PageSize);
        TurnPage(0);
        return journal.Timeline.Reverse().Skip(_logPage * PageSize).Take(PageSize);
    }

    public static JournalEntry[] History(JournalState journal, QuestEntry entry) =>
        journal.ForQuest(entry.Id).Where(e => e.Link?.StageId != entry.StageId || e.Text != entry.Text)
            .Reverse().ToArray();
}
