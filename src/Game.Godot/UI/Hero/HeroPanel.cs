using System.Globalization;
using System.Text;
using Game.Application;
using Game.Core.Definitions;
using Game.Presentation.Hero;
using Godot;

namespace Game.Godot.UI;

public partial class HeroPanel : JyPanel
{
	private const string AchievementGroup = "nick";

	[Export]
	public PackedScene SkillBoxScene { get; set; } = null!;

	private TabContainer _heroTabContainer = null!;
	private JyButton _adventureTabButton = null!;
	private JyButton _achievementTabButton = null!;
	private JyButton _masteryTabButton = null!;
	private RichTextLabel _adventurePageSubtitle = null!;
	private RichTextLabel _profileStatsLabel = null!;
	private VBoxContainer _modSections = null!;
	private bool _refreshQueued;
	private readonly Dictionary<string, int> _pages = new();
	private const int PageSize = 8;
	private global::Godot.Timer _profileStatsRefreshTimer = null!;
	private CheckBox _previewCheckBox = null!;
	private Label _completionLabel = null!;
	private RichTextLabel _achievementLabel = null!;
	private HeroSkillMasteryView _masteryView = null!;
	private bool _isMasteryViewInitialized;
	private readonly List<IDisposable> _subscriptions = [];

	public override void _Ready()
	{
		base._Ready();

		_heroTabContainer = GetNode<TabContainer>("%HeroTabContainer");
		_adventureTabButton = GetNode<JyButton>("%AdventureTabButton");
		_achievementTabButton = GetNode<JyButton>("%AchievementTabButton");
		_masteryTabButton = GetNode<JyButton>("%MasteryTabButton");
		_adventurePageSubtitle = GetNode<RichTextLabel>("%AdventurePageSubtitle");
		_profileStatsLabel = GetNode<RichTextLabel>("%ProfileStatsLabel");
		_modSections = GetNode<VBoxContainer>("%ModSections");
		_profileStatsRefreshTimer = GetNode<global::Godot.Timer>("%ProfileStatsRefreshTimer");
		_previewCheckBox = GetNode<CheckBox>("%PreviewCheckBox");
		_completionLabel = GetNode<Label>("%CompletionLabel");
		_achievementLabel = GetNode<RichTextLabel>("%AchievementLabel");
		_masteryView = CreateMasteryView();

		_adventureTabButton.Pressed += () => ShowTab(0);
		_achievementTabButton.Pressed += () => ShowTab(1);
		_masteryTabButton.Pressed += () => ShowTab(2);
		_previewCheckBox.Toggled += OnPreviewToggled;
		_profileStatsRefreshTimer.Timeout += OnProfileStatsRefreshTimeout;
		_subscriptions.Add(Game.Session.Events.Subscribe<ProfileChangedEvent>(OnProfileChanged));
		_subscriptions.Add(Game.Session.Events.Subscribe<ProfileLoadedEvent>(OnProfileLoaded));
		_subscriptions.Add(Game.Session.Events.Subscribe<AchievementUnlockedEvent>(OnAchievementUnlocked));
		_subscriptions.Add(Game.Session.Events.Subscribe<AdventureStateChangedEvent>(OnAdventureStateChanged));
		_subscriptions.Add(Game.Session.Events.Subscribe<SaveLoadedEvent>(OnSaveLoaded));
		if (Game.ContentRepository.Extensions.Views.Count > 0)
		{
			_subscriptions.Add(Game.Session.Events.SubscribeAll(OnViewDataChanged));
			if (Game.Session.Execution.CanSave) RenderSections();
		}

		Game.PlayTimeService.Checkpoint();
		RenderAdventure();
		RenderProfileStats();
		RenderAchievements();
		ShowTab(0);
	}

	public override void _ExitTree()
	{
		foreach (var subscription in _subscriptions)
		{
			subscription.Dispose();
		}

		_subscriptions.Clear();
	}

	private void ShowTab(int index)
	{
		if (index == 2 && !_isMasteryViewInitialized)
		{
			_masteryView.Initialize();
			_isMasteryViewInitialized = true;
		}

		_heroTabContainer.CurrentTab = index;
	}

	private void OnProfileChanged(ProfileChangedEvent _)
	{
		RenderProfileStats();
		RenderAchievements();
	}

	private void OnProfileLoaded(ProfileLoadedEvent _)
	{
		RenderProfileStats();
		RenderAchievements();
	}

	private void OnAchievementUnlocked(AchievementUnlockedEvent _) => RenderAchievements();

	private void OnAdventureStateChanged(AdventureStateChangedEvent _) => RenderAdventure();

	private void OnSaveLoaded(SaveLoadedEvent _)
	{
		RenderAdventure();
		RenderProfileStats();
		RenderAchievements();
	}

	private void OnProfileStatsRefreshTimeout()
	{
		Game.PlayTimeService.Checkpoint();
		RenderProfileStats();
	}

	private void OnViewDataChanged(ISessionEvent change)
	{
		if (change is SaveLoadedEvent or ExecutionAbortedEvent) _pages.Clear();
		if (change is not (ModFieldsChangedEvent or StoryStateChangedEvent or QuestBookChangedEvent
			or PartyChangedEvent or CharacterChangedEvent or CharacterLeveledUpEvent or ClockChangedEvent
			or MapReturnedEvent or MapChangedEvent or SaveLoadedEvent or ExecutionAbortedEvent
			or AdventureStateChangedEvent or InventoryChangedEvent or ChestChangedEvent or CurrencyChangedEvent
			or ProfileChangedEvent or AchievementUnlockedEvent)) return;
		if (_refreshQueued) return;
		_refreshQueued = true;
		Callable.From(() =>
		{
			_refreshQueued = false;
			if (IsInstanceValid(this) && IsInsideTree() && !IsQueuedForDeletion() && Game.Session.Execution.CanSave) RenderSections();
		}).CallDeferred();
	}

	private static Label SectionText(string text, int size, string color)
	{
		var label = new Label
		{
			Text = text, HorizontalAlignment = HorizontalAlignment.Center,
			VerticalAlignment = VerticalAlignment.Center, SizeFlagsHorizontal = SizeFlags.ExpandFill,
			AutowrapMode = TextServer.AutowrapMode.WordSmart, MouseFilter = MouseFilterEnum.Ignore
		};
		label.AddThemeFontSizeOverride("font_size", size);
		label.AddThemeColorOverride("font_color", new Color(color));
		return label;
	}

	private static Button SectionButton(string text, Action pressed, bool enabled)
	{
		var button = new Button
		{
			Text = text, Disabled = !enabled, ClipText = true, TooltipText = text,
			CustomMinimumSize = new Vector2(190, 50), MouseDefaultCursorShape = CursorShape.PointingHand
		};
		button.AddThemeFontSizeOverride("font_size", 27);
		button.AddThemeColorOverride("font_color", new Color("ffdea1"));
		button.Pressed += pressed;
		return button;
	}

	private void RenderSections()
	{
		foreach (var child in _modSections.GetChildren())
		{
			_modSections.RemoveChild(child);
			child.QueueFree();
		}
		var session = Game.Session;
		var state = session.State;
		bool IsCurrent() => IsInstanceValid(this) && IsInsideTree() && !IsQueuedForDeletion() &&
			ReferenceEquals(session, Game.Session) && ReferenceEquals(state, session.State) && session.Execution.CanSave;
		var sections = session.Extensions.Views();
		_modSections.Visible = sections.Count > 0;
		foreach (var section in sections)
		{
			_modSections.AddChild(SectionText(section.Title, 32, "f0ebe3"));
			var header = new HBoxContainer();
			_modSections.AddChild(header);
			foreach (var title in section.Headers) header.AddChild(SectionText(title, 26, "dfc69f"));
			if (section.Button != null) header.AddChild(new Control { CustomMinimumSize = new Vector2(190, 0) });
			int last = Math.Max(0, (section.Rows.Count - 1) / PageSize);
			int page = Math.Clamp(_pages.GetValueOrDefault(section.Id), 0, last);
			if (section.Rows.Count == 0) _modSections.AddChild(SectionText("暂无", 27, "bbb5ab"));
			foreach (var row in section.Rows.Skip(page * PageSize).Take(PageSize))
			{
				var line = new HBoxContainer();
				_modSections.AddChild(line);
				foreach (var cell in row.Cells) line.AddChild(SectionText(cell, 29, "fbf8f1"));
				if (section.Button is not { } caption) continue;
				line.AddChild(SectionButton(caption, () =>
				{
					if (!IsCurrent()) return;
					try { session.Extensions.Press(section.Id, row.Id); }
					catch (Exception error)
					{
						Game.Logger.Error($"MOD action failed in {section.Id}", error);
						UIRoot.Instance.ShowToast("操作失败，请查看日志", ToastTone.Error);
					}
				}, row.Enabled));
			}
			if (last == 0) continue;
			void Turn(int next)
			{
				if (!IsCurrent()) return;
				_pages[section.Id] = next;
				Callable.From(() => { if (IsCurrent()) RenderSections(); }).CallDeferred();
			}
			var pager = new HBoxContainer();
			_modSections.AddChild(pager);
			pager.AddChild(SectionButton("上一页", () => Turn(page - 1), page > 0));
			pager.AddChild(SectionText($"{page + 1} / {last + 1}", 26, "dfc69f"));
			pager.AddChild(SectionButton("下一页", () => Turn(page + 1), page < last));
		}
	}

	private void RenderAdventure()
	{
		var adventure = Game.State.Adventure;
		var noRegretTag = adventure.NoRegret
			? " [color=#c58aa7]【无悔】[/color]"
			: string.Empty;
		var builder = new StringBuilder(
			"[center][font_size=34][color=#f0ebe3]本周目历练[/color][/font_size]\n[table=5]");
		AppendAdventureStat(builder, "门派", ResolveSectName(), "#fbf8f1");
		AppendAdventureStat(builder, "道德", adventure.Morality.ToString(CultureInfo.InvariantCulture), "#fbf8f1");
		AppendAdventureStat(
			builder,
			"难度",
			GameDifficultyFormatter.FormatNameCn(adventure.Difficulty) + noRegretTag,
			"#d86b62");
		AppendAdventureStat(builder, "周目", adventure.Round.ToString(CultureInfo.InvariantCulture), "#fbf8f1");
		AppendAdventureStat(
			builder,
			"血内上限",
			Game.CharacterResourceLimitPolicy.GetMaxHpMp().ToString(CultureInfo.InvariantCulture),
			"#fbf8f1");
		builder.Append("[/table]\n[font_size=32][color=#f0ebe3]人物好感[/color][/font_size]\n");
		AppendFavorabilityGrid(builder);
		builder.Append("[/center]");
		_adventurePageSubtitle.Text = builder.ToString();
	}

	private void RenderProfileStats()
	{
		var profile = Game.Profile;
		var builder = new StringBuilder(
			"[center][font_size=34][color=#f0ebe3]生涯留痕[/color][/font_size]\n[table=3]");
		AppendProfileStat(builder, "死亡次数", profile.DeathCount.ToString(CultureInfo.InvariantCulture), "#d86b62");
		AppendProfileStat(builder, "存档次数", profile.SaveCount.ToString(CultureInfo.InvariantCulture), "#fbf8f1");
		AppendProfileStat(builder, "击杀数量", profile.KillCount.ToString(CultureInfo.InvariantCulture), "#fbf8f1");
		AppendProfileStat(builder, "通关次数", profile.CompletionCount.ToString(CultureInfo.InvariantCulture), "#fbf8f1");
		AppendProfileStat(builder, "最高周目", profile.HighestRound.ToString(CultureInfo.InvariantCulture), "#fbf8f1");
		AppendProfileStat(builder, "总游玩时间", PlayTimeFormatter.FormatHoursAndMinutes(profile.TotalPlayTimeSeconds), "#fbf8f1");
		builder.Append("[/table][/center]");
		_profileStatsLabel.Text = builder.ToString();
	}

	private static void AppendAdventureStat(StringBuilder builder, string title, string value, string valueColor)
	{
		builder.Append("[cell expand=1 shrink=false padding=18,12,18,12][center][font_size=32][color=#e8e2d9]");
		builder.Append(title);
		builder.Append("[/color][/font_size]\n[font_size=38][color=");
		builder.Append(valueColor);
		builder.Append(']');
		builder.Append(value);
		builder.Append("[/color][/font_size][/center][/cell]");
	}

	private static void AppendProfileStat(StringBuilder builder, string title, string value, string valueColor)
	{
		builder.Append("[cell expand=1 shrink=false padding=30,14,30,14][center][font_size=32][color=#e8e2d9]");
		builder.Append(title);
		builder.Append("[/color][/font_size]\n[font_size=40][color=");
		builder.Append(valueColor);
		builder.Append(']');
		builder.Append(value);
		builder.Append("[/color][/font_size][/center][/cell]");
	}

	private static void AppendFavorabilityGrid(StringBuilder builder)
	{
		var favorabilityViews = HeroFavorabilityPresenter.Build(
			Game.State.Adventure,
			Game.State.Party,
			Game.ContentRepository);
		if (favorabilityViews.Count == 0)
		{
			builder.Append("[font_size=32][color=#bbb5ab]暂无[/color][/font_size]");
			return;
		}

		builder.Append("[table=4]");
		foreach (var favorability in favorabilityViews)
		{
			builder.Append("[cell expand=1 shrink=false padding=18,8,18,8][center][font_size=32][color=#f0ebe3]");
			builder.Append(favorability.DisplayName);
			builder.Append("[/color]  [color=#fbf8f1]");
			builder.Append(favorability.Value);
			builder.Append("[/color][/font_size][/center][/cell]");
		}
		builder.Append("[/table]");
	}

	private void RenderAchievements()
	{
		var achievements = Game.ContentRepository.GetResourcesByGroup(AchievementGroup);
		_completionLabel.Text = BuildCompletionText(achievements);
		_achievementLabel.Text = BuildAchievementsText(achievements, _previewCheckBox.ButtonPressed);
	}

	private HeroSkillMasteryView CreateMasteryView() =>
		new(
			GetNode<VirtualGrid>("%VirtualGrid"),
			SkillBoxScene,
			new HeroSkillMasteryPresenter(
				Game.ContentRepository,
				Game.SkillMaxLevelPolicy,
				Game.Config.AbsoluteSkillMaxLevel),
			GetNode<JyButton>("%AllButton"),
			GetNode<JyButton>("%QuanzhangButton"),
			GetNode<JyButton>("%JianfaButton"),
			GetNode<JyButton>("%DaofaButton"),
			GetNode<JyButton>("%QimenButton"),
			GetNode<JyButton>("%NeigongButton"),
			GetNode<CheckBox>("%MasteryPreviewHardMaxCheckBox"));

	private void OnPreviewToggled(bool _) =>
		RenderAchievements();

	private static string BuildAchievementsText(
		IReadOnlyList<ResourceDefinition> achievements,
		bool isPreviewEnabled)
	{
		var builder = new StringBuilder();
		for (var index = 0; index < achievements.Count; index++)
		{
			var achievement = achievements[index];
			var title = GetAchievementTitle(achievement);
			var description = achievement.Value.Trim();
			var isUnlocked = Game.Profile.IsAchievementUnlocked(title);
			var color = isUnlocked ? "green" : "red";

			builder.Append("[color=");
			builder.Append(color);
			builder.Append(']');
			builder.Append(title);
			if (isUnlocked || isPreviewEnabled)
			{
				if (!string.IsNullOrWhiteSpace(description))
				{
					builder.Append(": ");
					builder.Append(description);
				}
			}
			else
			{
				builder.Append(": 尚未解锁");
			}
			builder.Append("[/color]");

			if (index < achievements.Count - 1)
			{
				builder.AppendLine();
			}
		}

		return builder.ToString();
	}

	private static string BuildCompletionText(IReadOnlyList<ResourceDefinition> achievements)
	{
		if (achievements.Count == 0)
		{
			return "完成度：0.00%";
		}

		var unlockedCount = achievements.Count(achievement => Game.Profile.IsAchievementUnlocked(GetAchievementTitle(achievement)));
		var completionRate = unlockedCount * 100d / achievements.Count;
		return $"完成度：{completionRate.ToString("0.00", CultureInfo.InvariantCulture)}%";
	}

	private static string ResolveSectName()
	{
		var sectId = Game.State.Adventure.SectId;
		if (string.IsNullOrWhiteSpace(sectId))
		{
			return "无门派";
		}

		if (Game.ContentRepository.TryGetSect(sectId, out var sect))
		{
			return sect.Name;
		}

		Game.Logger.Warning($"Hero panel sect definition is missing: {sectId}");
		return sectId;
	}

	private static string GetAchievementTitle(ResourceDefinition achievement)
	{
		const string prefix = "nick.";
		return achievement.Id.StartsWith(prefix, StringComparison.Ordinal)
			? achievement.Id[prefix.Length..]
			: achievement.Id;
	}
}
