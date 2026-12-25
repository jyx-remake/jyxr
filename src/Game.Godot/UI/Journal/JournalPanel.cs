using Game.Application;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Presentation.Journal;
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
        (QuestCategory.Encounter, "奇遇"), (QuestCategory.Rumor, "传闻"), (null, "江湖手记"),
    ];
    private static readonly (QuestStatus Status, string Name)[] Groups =
    [
        (QuestStatus.Active, "进行中"), (QuestStatus.Available, "可接取"), (QuestStatus.Rumor, "听闻"),
        (QuestStatus.Completed, "已完成"),
        (QuestStatus.Missed, "已错过"), (QuestStatus.Failed, "未达成"), (QuestStatus.Declined, "已谢绝"),
    ];

    private readonly List<IDisposable> _subscriptions = [];
    private readonly JournalBrowser _browser = new();
    private HBoxContainer _tabs = null!;
    private VBoxContainer _list = null!, _details = null!, _log = null!;
    private CenterContainer _tracking = null!;
    private ScrollContainer _textScroll = null!, _listScroll = null!, _logScroll = null!;
    private Control _book = null!;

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
        _subscriptions.Add(events.Subscribe<ExecutionAbortedEvent>(_ => Refresh()));
        _subscriptions.Add(events.Subscribe<QuestBookChangedEvent>(_ =>
        {
            if (_browser.Page is null) return;
            _browser.FollowSelection(Game.Session.Quests.Entries);
            Refresh();
        }));
        _subscriptions.Add(events.Subscribe<JournalChangedEvent>(_ => { if (_browser.Page is null) Refresh(); }));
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
        _browser.OpenDefault(Game.Session.Quests.Entries);
        ResetScroll();
    }

    public void Open(QuestCategory? category, string? id = null)
    {
        _browser.Open(Game.Session.Quests.Entries, category, id);
        ResetScroll();
    }

    private void ResetScroll()
    {
        _listScroll.ScrollVertical = _textScroll.ScrollVertical = _logScroll.ScrollVertical = 0;
        Refresh();
    }

    private void Refresh()
    {
        Clear(_tabs);
        foreach (var (page, name) in Pages)
            _tabs.AddChild(ActionButton(name, () => Open(page), _browser.Page == page));
        _book.Visible = _browser.Page is not null;
        _logScroll.Visible = _browser.Page is null;
        if (_browser.Page is null)
        {
            Clear(_log);
            var timeline = _browser.Timeline(Game.State.Journal);
            var last = _browser.LastPage;
            var logPage = _browser.LogPage;
            if (last > 0)
            {
                var navigation = new HBoxContainer();
                _log.AddChild(navigation);
                if (logPage > 0) navigation.AddChild(ActionButton("较新一页", () => TurnPage(-1), false));
                navigation.AddChild(ActionButton($"第 {logPage + 1} / {last + 1} 页　回到最新", () => TurnPage(-logPage), true));
                if (logPage < last) navigation.AddChild(ActionButton("更早一页", () => TurnPage(1), false));
            }
            foreach (var entry in timeline)
            {
                var label = JournalEntryScene.Instantiate<JournalEntryLabel>();
                label.Setup(entry, Game.Session.Quests.HistoricalTitle(entry));
                _log.AddChild(label);
            }
            if (_log.GetChildCount() == 0) Write(_log, "江湖路远，尚无记事。");
            return;
        }

        Clear(_list);
        Clear(_details);
        Clear(_tracking);
        var rows = _browser.Rows(Game.Session.Quests.Entries);
        var selected = _browser.Selected(rows);
        foreach (var (status, name) in Groups)
        {
            var group = rows.Where(e => e.Status == status).ToArray();
            if (group.Length == 0) continue;
            bool expanded = _browser.IsExpanded(status);
            _list.AddChild(ActionButton($"{(expanded ? "－" : "＋")} {name}（{group.Length}）", () =>
            {
                _browser.Toggle(status);
                _textScroll.ScrollVertical = 0;
                Refresh();
            }, false, left: true, header: true));
            if (!expanded) continue;
            foreach (var row in group)
            {
                var suffix = row.Deadline is null ? row.Progress : $"{(row.DueSoon ? "将到期" : "限时")}  {row.Progress}";
                var button = ActionButton($"{(row.Tracked ? "◆" : "◇")} {row.Title}   {suffix}", () =>
                {
                    _browser.Select(row.Id);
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

    private void TurnPage(int difference)
    {
        _browser.TurnPage(difference);
        _logScroll.ScrollVertical = 0;
        Refresh();
    }

    private void ShowDetails(QuestEntry entry)
    {
        Write(_details, entry.Title, 43, Red);
        if (!string.IsNullOrWhiteSpace(entry.Description)) Write(_details, entry.Description);
        if (entry.Deadline is { } due)
            Write(_details, "约定时辰　" + ClockFormatter.FormatDateTimeCn(ClockState.Restore(due)), 28, Red);
        Write(_details, entry.Status switch
        {
            QuestStatus.Active => "【当前进展】",
            QuestStatus.Rumor => "【听闻】",
            QuestStatus.Available => "【可接取】",
            _ => "【结局】",
        }, 31, Pine);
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
        foreach (var hint in entry.Hints) Write(_details, hint, 28, Pine);
        foreach (var destination in Game.Session.Quests.Markers.Destinations(entry))
            Write(_details, "去处　" + destination, 28, Red);
        var history = JournalBrowser.History(Game.State.Journal, entry);
        if (history.Length > 0)
        {
            Write(_details, "【经过】", 31, Pine);
            foreach (var past in history)
            {
                Write(_details, ClockFormatter.FormatDateTimeCn(ClockState.Restore(past.Timestamp)), 24, Red);
                Write(_details, past.Text, 27);
            }
        }
        if (!entry.CanTrack) return;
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
