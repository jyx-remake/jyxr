using Game.Application;
using Game.Core.Definitions;
using Game.Core.Model;
using Godot;

namespace Game.Godot.UI;

public partial class JournalPanel : JyPanel
{
    [Export] public PackedScene JournalEntryScene { get; set; } = null!;

    private static readonly Color Ink = new("33291e");
    private static readonly Color Red = new("913d25");
    private static readonly Color Pine = new("245949");
    private static readonly (QuestCategory? Category, string Name)[] Pages =
    [
        (QuestCategory.Main, "主线"), (QuestCategory.Side, "支线"), (QuestCategory.Sect, "门派"),
        (QuestCategory.Encounter, "奇遇"), (QuestCategory.Rumor, "传闻"), (null, "江湖日志"),
    ];
    private static readonly (QuestStatus Status, string Name)[] Groups =
    [
        (QuestStatus.Active, "进行中"), (QuestStatus.Completed, "已完成"),
        (QuestStatus.Missed, "已错过"), (QuestStatus.Failed, "未达成"), (QuestStatus.Declined, "已谢绝"),
    ];

    private readonly List<IDisposable> _subscriptions = [];
    private readonly HashSet<QuestStatus> _expanded = [QuestStatus.Active];
    private HBoxContainer _tabs = null!;
    private VBoxContainer _list = null!, _details = null!, _log = null!;
    private CenterContainer _tracking = null!;
    private ScrollContainer _textScroll = null!, _listScroll = null!, _logScroll = null!;
    private Control _book = null!;
    private QuestCategory? _page;
    private string? _selected;

    public override void _Ready()
    {
        base._Ready();
        _tabs = GetNode<HBoxContainer>("%Tabs");
        _book = GetNode<Control>("%Book");
        _list = GetNode<VBoxContainer>("%QuestList");
        _details = GetNode<VBoxContainer>("%Details");
        _tracking = GetNode<CenterContainer>("%Tracking");
        _textScroll = GetNode<ScrollContainer>("%TextScroll");
        _listScroll = GetNode<ScrollContainer>("%ListScroll");
        _logScroll = GetNode<ScrollContainer>("%LogScroll");
        _log = GetNode<VBoxContainer>("%EntryContainer");
        var events = Game.Session.Events;
        _subscriptions.Add(events.Subscribe<SaveLoadedEvent>(_ => OpenDefault()));
        _subscriptions.Add(events.Subscribe<QuestBookChangedEvent>(_ => Refresh()));
        _subscriptions.Add(events.Subscribe<JournalChangedEvent>(_ => { if (_page is null) Refresh(); }));
        OpenDefault();
    }

    public override void _ExitTree()
    {
        foreach (var subscription in _subscriptions) subscription.Dispose();
        _subscriptions.Clear();
        base._ExitTree();
    }

    private void OpenDefault()
    {
        var first = Game.Session.Quests.Entries.OrderByDescending(e => e.Tracked)
            .ThenBy(e => e.Status).ThenBy(e => e.Category).FirstOrDefault();
        Open(first?.Category);
    }

    public void Open(QuestCategory? category, string? id = null)
    {
        _page = category;
        var first = Game.Session.Quests.Entries.Where(e => e.Category == category)
            .OrderByDescending(e => e.Id == id).ThenBy(e => e.Status).ThenByDescending(e => e.Tracked).FirstOrDefault();
        _selected = first?.Id;
        _expanded.Clear();
        _expanded.Add(first?.Status ?? QuestStatus.Active);
        _listScroll.ScrollVertical = _textScroll.ScrollVertical = _logScroll.ScrollVertical = 0;
        Refresh();
    }

    private void Refresh()
    {
        Clear(_tabs);
        foreach (var (page, name) in Pages)
            _tabs.AddChild(ActionButton(name, () => Open(page), _page == page));
        _book.Visible = _page is not null;
        _logScroll.Visible = _page is null;
        if (_page is null)
        {
            Clear(_log);
            foreach (var entry in Game.State.Journal.Entries.Reverse())
            {
                var label = JournalEntryScene.Instantiate<JournalEntryLabel>();
                label.Setup(entry);
                _log.AddChild(label);
            }
            if (_log.GetChildCount() == 0) Write(_log, "江湖路远，尚无记事。");
            return;
        }

        Clear(_list);
        Clear(_details);
        Clear(_tracking);
        var rows = Game.Session.Quests.Entries.Where(e => e.Category == _page)
            .OrderByDescending(e => e.Tracked).ThenBy(e => e.Id, StringComparer.Ordinal).ToArray();
        var selected = rows.FirstOrDefault(e => e.Id == _selected && _expanded.Contains(e.Status))
            ?? rows.OrderBy(e => e.Status).FirstOrDefault(e => _expanded.Contains(e.Status));
        _selected = selected?.Id;
        foreach (var (status, name) in Groups)
        {
            var group = rows.Where(e => e.Status == status).ToArray();
            if (group.Length == 0 && status is QuestStatus.Failed or QuestStatus.Declined) continue;
            bool expanded = _expanded.Contains(status);
            _list.AddChild(ActionButton($"{(expanded ? "－" : "＋")} {name}（{group.Length}）", () =>
            {
                if (!_expanded.Remove(status)) _expanded.Add(status);
                _textScroll.ScrollVertical = 0;
                Refresh();
            }, false, left: true, header: true));
            if (!expanded) continue;
            foreach (var row in group)
            {
                var suffix = row.Deadline is null ? row.Progress : $"{(row.DueSoon ? "将到期" : "限时")}  {row.Progress}";
                var button = ActionButton($"{(row.Tracked ? "◆" : "◇")} {row.Title}   {suffix}", () =>
                {
                    _selected = row.Id;
                    _textScroll.ScrollVertical = 0;
                    Refresh();
                }, selected == row, left: true);
                button.TooltipText = row.Title;
                _list.AddChild(button);
            }
        }
        if (selected is null)
        {
            Write(_details, rows.Length == 0 ? "此页尚无记载。" : "展开左侧条目，查看详情。");
            return;
        }
        ShowDetails(selected);
    }

    private void ShowDetails(QuestEntry entry)
    {
        Write(_details, entry.Title, 43, Red);
        if (!string.IsNullOrWhiteSpace(entry.Description)) Write(_details, entry.Description);
        if (entry.Deadline is { } due)
            Write(_details, "约定时辰　" + ClockFormatter.FormatDateTimeCn(ClockState.Restore(due)), 28, Red);
        var active = entry.Status == QuestStatus.Active;
        Write(_details, active ? "【当前进展】" : "【结局】", 31, Pine);
        Write(_details, entry.Text);
        foreach (var goal in entry.Objectives)
        {
            var count = goal.Target == 1 ? "" : $"　{goal.Current}/{goal.Target}";
            Write(_details, $"{(goal.Done ? "✓" : "○")}  {goal.Text}{count}", 28, goal.Done ? Pine : Ink);
        }
        if (!string.IsNullOrWhiteSpace(entry.Clue))
        {
            Write(_details, "【线索】", 31, Pine);
            Write(_details, entry.Clue);
        }
        if (entry.MapId is { } target)
        {
            var map = Game.ContentRepository.GetMap(target);
            var place = map.Locations.FirstOrDefault(x => x.Id == entry.LocationId);
            Write(_details, "去处　" + map.Name + (place is null ? "" : " · " + (place.Name ?? place.Id)), 28, Red);
        }
        if (!active) return;
        var track = ActionButton(entry.Tracked ? "取消追踪" : "追踪任务",
            () => Game.Session.Quests.Track(entry.Id, !entry.Tracked), true);
        track.CustomMinimumSize = new Vector2(270, 58);
        _tracking.AddChild(track);
    }

    private static void Clear(Node node)
    {
        foreach (var child in node.GetChildren())
        {
            node.RemoveChild(child);
            child.QueueFree();
        }
    }

    private static void Write(Container parent, string text, int size = 29, Color? color = null)
    {
        var label = new Label { Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart,
            SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore };
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", color ?? Ink);
        label.AddThemeConstantOverride("line_spacing", 6);
        parent.AddChild(label);
    }

    private static Button ActionButton(string text, Action action, bool selected, bool left = false, bool header = false)
    {
        var button = new Button
        {
            Text = text, ClipText = true, SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, 54), MouseDefaultCursorShape = CursorShape.PointingHand,
            Alignment = left ? HorizontalAlignment.Left : HorizontalAlignment.Center,
        };
        button.AddThemeFontSizeOverride("font_size", left ? 28 : 31);
        foreach (var state in new[] { "normal", "hover", "pressed", "hover_pressed" })
        {
            var highlighted = selected || state != "normal";
            var shade = selected ? Pine : highlighted ? new Color("795330") :
                header ? new Color("b3956930") : Colors.Transparent;
            button.AddThemeStyleboxOverride(state, new StyleBoxFlat { BgColor = shade, ContentMarginLeft = 14, ContentMarginRight = 14 });
            button.AddThemeColorOverride(state == "normal" ? "font_color" : $"font_{state}_color",
                highlighted ? new Color("fff5d9") : header ? Red : Ink);
        }
        button.AddThemeColorOverride("font_focus_color", selected ? Colors.White : Ink);
        button.Pressed += action;
        return button;
    }
}
