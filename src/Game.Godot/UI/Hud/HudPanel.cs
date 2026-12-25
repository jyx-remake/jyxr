using System.Linq;
using Game.Application;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Model.Character;
using Game.Godot.Resources;
using Godot;

namespace Game.Godot.UI;

public partial class HudPanel : Control
{
	private Label _mapLabel = null!;
	private Label _dateTimeLabel = null!;
	private Label _silverLabel = null!;
	private Label _goldLabel = null!;
	private TextureRect _runInfo = null!;
	private AvatarBox _heroBox = null!;
	private JyButton _heroButton = null!;
	private JyButton _teamButton = null!;
	private JyButton _backpackButton = null!;
	private JyButton _logButton = null!;
	private JyButton _systemButton = null!;
	private VBoxContainer _tracker = null!, _tracked = null!;
	private ScrollContainer _trackerScroll = null!;
	private Button _fold = null!;
	private IReadOnlyCollection<QuestEntry>? _displayed;
	private bool _folded;

	public override void _Ready()
	{
		_mapLabel = GetNode<Label>("%MapLabel");
		_dateTimeLabel = GetNode<Label>("%DataTimeLabel");
		_silverLabel = GetNode<Label>("%SilverIngotLabel");
		_goldLabel = GetNode<Label>("%GlodIngotLabel");
		_runInfo = GetNode<TextureRect>("%RunInfo");
		_heroBox = GetNode<AvatarBox>("%HeroBox");
		_heroButton = GetNode<JyButton>("%HeroButton");
		_teamButton = GetNode<JyButton>("%TeamButton");
		_backpackButton = GetNode<JyButton>("%BackpackButton");
		_logButton = GetNode<JyButton>("%LogButton");
		_systemButton = GetNode<JyButton>("%SystemButton");
		_tracker = GetNode<VBoxContainer>("%QuestTracker");
		_tracked = GetNode<VBoxContainer>("%TrackedQuests");
		_trackerScroll = GetNode<ScrollContainer>("%TrackerScroll");
		_fold = GetNode<Button>("%FoldQuests");
		_fold.Pressed += () =>
		{
			_folded = !_folded;
			UpdateFold();
		};

		_heroButton.Pressed += OnHeroButtonPressed;
		_teamButton.Pressed += OnTeamButtonPressed;
		_backpackButton.Pressed += () => UIRoot.Instance.ShowInventoryPanel();
		_logButton.Pressed += () => UIRoot.Instance.ShowGameLogPanel();
		_systemButton.Pressed += () => UIRoot.Instance.ShowSystemPanel();
	}

	public void Refresh()
	{
		if (!Game.IsInitialized)
		{
			return;
		}

		_mapLabel.Text = ResolveCurrentMapName();
		_dateTimeLabel.Text = ClockFormatter.FormatDateTimeCn(Game.State.Clock);
		_silverLabel.Text = Game.State.Currency.Silver.ToString();
		_goldLabel.Text = Game.Profile.Yuanbao.ToString();
		_runInfo.TooltipText = BuildAdventureInfoTooltip(Game.State.Adventure);
		_heroBox.SetAvatarTexture(ResolveHeroPortrait());
		RefreshTracker();
	}

	private void UpdateFold()
	{
		_trackerScroll.Visible = !_folded;
		_fold.Text = $"江湖诸事  ·  {_tracked.GetChildCount()}     {(_folded ? "展开" : "收起")}";
	}

	private void RefreshTracker()
	{
		var entries = Game.Session.Quests.Entries;
		if (ReferenceEquals(_displayed, entries)) return;
		_displayed = entries;
		foreach (var child in _tracked.GetChildren())
		{
			_tracked.RemoveChild(child);
			child.QueueFree();
		}
		foreach (var entry in entries.Where(e => e.Tracked).OrderBy(e => e.Category).ThenBy(e => e.Id, StringComparer.Ordinal))
		{
			var due = entry.Deadline is null ? "" : "\n" + ClockFormatter.FormatDateTimeCn(ClockState.Restore(entry.Deadline));
			var button = new Button
			{
				Text = $"◆ {(entry.DueSoon ? "将到期 · " : "")}{entry.Title}  {entry.Progress}\n{entry.Text}{due}", TooltipText = entry.Text + due,
				Alignment = HorizontalAlignment.Left, AutowrapMode = TextServer.AutowrapMode.WordSmart,
				CustomMinimumSize = new Vector2(0, 100),
				MouseDefaultCursorShape = CursorShape.PointingHand,
			};
			button.AddThemeFontSizeOverride("font_size", 22);
			button.AddThemeColorOverride("font_color", new Color("fff0c7"));
			button.AddThemeStyleboxOverride("normal", new StyleBoxFlat { BgColor = new Color("211e19dc"), ContentMarginLeft = 12 });
			button.Pressed += () =>
			{
				if (UIRoot.Instance.ShowGameLogPanel() is JournalPanel book) book.Open(entry.Category, entry.Id);
			};
			_tracked.AddChild(button);
		}
		int count = _tracked.GetChildCount();
		_tracker.Visible = count > 0;
		_trackerScroll.CustomMinimumSize = new Vector2(0, Math.Min(3, count) * 104);
		UpdateFold();
	}

	private void OnHeroButtonPressed() => UIRoot.Instance.ShowHeroPanel();

	private void OnTeamButtonPressed() => UIRoot.Instance.ShowPartyPanel();

	private static string ResolveCurrentMapName()
	{
		var mapId = Game.State.Location.CurrentMapId;
		if (string.IsNullOrWhiteSpace(mapId))
		{
			return string.Empty;
		}

		if (Game.ContentRepository.TryGetMap(mapId, out var map))
		{
			return map.Name;
		}

		Game.Logger.Warning($"HUD map definition is missing: {mapId}");
		return mapId;
	}

	private static Texture2D? ResolveHeroPortrait()
	{
		var hero = TryGetHero();
		return hero is null
			? null
			: AssetResolver.LoadTexture(hero.Portrait);
	}

	private static CharacterInstance? TryGetHero()
	{
		var party = Game.State.Party;
		if (party.TryGetMember(PartyAccess.HeroCharacterId, out var hero))
		{
			return hero;
		}

		return party.Members.FirstOrDefault();
	}

	private static string BuildAdventureInfoTooltip(AdventureState adventure) =>
		$"当前难度：{GameDifficultyFormatter.FormatNameCn(adventure.Difficulty)}\n当前周目：{adventure.Round}";
}
