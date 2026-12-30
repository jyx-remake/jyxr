using Game.Godot.Resources;
using Godot;

namespace Game.Godot.UI.Story;

public partial class StoryDialoguePanel : Control
{
	private const double TypewriterCharactersPerSecond = 36d;
	private const float DesignWidth = 1920f;
	private const float DesignHeight = 1080f;
	private const float MaxTextWidth = 1600f;
	private Control _contentRoot = null!;
	private NinePatchRect _frame = null!;
	private bool _frameLoaded;
	private TaskCompletionSource<bool>? _completionSource;
	private AvatarBox _avatarBox = null!;
	private DialoguePortraitView _portraitView = null!;
	private Label _speakerLabel = null!;
	private RichTextLabel _contentLabel = null!;
	private Control _contentViewport = null!;
	private readonly List<DialoguePage> _pages = [];
	private int _pageIndex;
	private int _readingPosition;
	private Button _skipButton = null!;
	private bool _isTyping;
	private bool _isSkipping;
	private double _typewriterProgress;
	private int _typewriterTargetCharacters;
	private sealed record DialoguePage(float Offset, int Start, int End);

	public int PresentationVersion { get; private set; }
	public bool Skipping => _isSkipping || Input.IsActionPressed("ui-ctrl");

	public override void _Ready()
	{
		_contentRoot = GetNode<Control>("%ContentRoot");
		_frame = GetNode<NinePatchRect>("%Frame");
		_avatarBox = GetNode<AvatarBox>("%AvatarBox");
		_portraitView = GetNode<DialoguePortraitView>("%DialoguePortraitView");
		_speakerLabel = GetNode<Label>("%SpeakerLabel");
		_contentLabel = GetNode<RichTextLabel>("%ContentLabel");
		_contentViewport = GetNode<Control>("%ContentViewport");
		_skipButton = GetNode<Button>("%SkipButton");

		_skipButton.Pressed += RequestSkip;
		SetProcess(false);
		HidePanel();
		Resized += UpdateLayout;
		UpdateLayout();
	}

	private void UpdateLayout()
	{
		var bounds = new Rect2(Vector2.Zero, Size);
		if (global::Game.Godot.Game.IsMobilePlatform)
		{
			Rect2 safeArea = DisplayServer.GetDisplaySafeArea();
			var safeBounds = bounds.Intersection(GetScreenTransform().AffineInverse() * safeArea);
			if (safeBounds.HasArea())
			{
				bounds = safeBounds;
			}
		}
		if (!bounds.HasArea())
		{
			return;
		}

		// Preserve the original portrait and ornament sizes. Leave 10% of extra width on each side.
		var scale = Math.Min(bounds.Size.X / DesignWidth, bounds.Size.Y / DesignHeight);
		var width = DesignWidth + (bounds.Size.X / scale - DesignWidth) * 0.8f;
		_contentRoot.Scale = Vector2.One * scale;
		_contentRoot.Size = new Vector2(width, DesignHeight);
		_contentRoot.Position = new Vector2(bounds.GetCenter().X - width * scale / 2, bounds.End.Y - DesignHeight * scale);

		var textureSize = _frame.Texture.GetSize();
		_frame.Scale = new Vector2(1888f / textureSize.X, 670f / textureSize.Y);
		_frame.Size = new Vector2((width - 32f) / _frame.Scale.X, textureSize.Y);

		var textWidth = Math.Min(MaxTextWidth, width - _contentViewport.Position.X - 199f);
		var localWidth = textWidth / _contentViewport.Scale.X;
		if (Mathf.IsEqualApprox(localWidth, _contentViewport.Size.X))
		{
			return;
		}
		_contentViewport.Size = new Vector2(localWidth, _contentViewport.Size.Y);
		if (Visible && _pages.Count > 0)
		{
			ReflowPages();
		}
	}

	private void ReflowPages()
	{
		var visible = _contentLabel.VisibleCharacters;
		if (_isTyping)
		{
			_readingPosition = Math.Max(_pages[_pageIndex].Start, visible - 1);
		}
		BuildPages();
		// Resizing repeatedly must not advance the reader through the document.
		_pageIndex = _pages.FindLastIndex(page => page.Start <= _readingPosition);
		var page = _pages[_pageIndex];
		_contentLabel.Position = new Vector2(0, -page.Offset);
		if (!_isTyping || visible >= page.End)
		{
			RevealCurrentPage();
			return;
		}
		_typewriterProgress = visible - page.Start;
		_typewriterTargetCharacters = page.End - page.Start;
		_contentLabel.VisibleCharacters = visible;
	}

	public override void _Process(double delta)
	{
		if (!_isTyping)
		{
			return;
		}

		_typewriterProgress += delta * TypewriterCharactersPerSecond;
		var visibleCharacters = Math.Min(
			_typewriterTargetCharacters,
			Math.Max(1, (int)Math.Floor(_typewriterProgress)));
		_contentLabel.VisibleCharacters = _pages[_pageIndex].Start + visibleCharacters;

		if (visibleCharacters >= _typewriterTargetCharacters)
		{
			RevealCurrentPage();
		}
	}

	public override void _GuiInput(InputEvent @event)
	{
		OnAdvanceGuiInput(@event);
	}

	public override void _UnhandledInput(InputEvent @event)
	{
		if (!Visible || _completionSource is null || _completionSource.Task.IsCompleted)
		{
			return;
		}

		if (@event.IsActionPressed("ui-ctrl"))
		{
			Complete();
			AcceptEvent();
			return;
		}

		if (@event.IsActionPressed("ui_accept") ||
			@event.IsActionPressed("ui_select") ||
			@event.IsActionPressed("ui_text_submit"))
		{
			Advance();
			AcceptEvent();
		}
	}

	public async Task ShowAsync(
		DialogueSpeakerPresentation? presentation,
		string? text,
		CancellationToken cancellationToken = default)
	{
		Configure(presentation, text);
		var version = PresentationVersion;
		try
		{
			await AwaitCompletionAsync(cancellationToken);
		}
		finally
		{
			_ = HideWhenIdleAsync(version);
		}
	}

	private async Task HideWhenIdleAsync(int version)
	{
		if (!IsInsideTree())
		{
			return;
		}

		await ToSignal(GetTree().CreateTimer(0.01d), SceneTreeTimer.SignalName.Timeout);
		if (GodotObject.IsInstanceValid(this) && IsInsideTree() && PresentationVersion == version)
		{
			HidePanel();
		}
	}

	private void Configure(DialogueSpeakerPresentation? presentation, string? text)
	{
		_completionSource?.TrySetCanceled();
		_completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);
		PresentationVersion += 1;

		if (_isSkipping)
		{
			_completionSource.TrySetResult(true);
			HidePanel();
			return;
		}

		if (presentation is not null)
		{
			Apply(presentation, text ?? string.Empty);
			Show();
		}
	}

	private async Task AwaitCompletionAsync(CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested();
		var completion = _completionSource;
		if (completion is null)
		{
			throw new InvalidOperationException("Dialogue panel must be configured before awaiting completion.");
		}

		using var registration = cancellationToken.Register(() => completion.TrySetCanceled(cancellationToken));
		if (!completion.Task.IsCompleted && Input.IsActionPressed("ui-ctrl"))
		{
			await ToSignal(GetTree().CreateTimer(0.1d), SceneTreeTimer.SignalName.Timeout);
			return;
		}

		await completion.Task;
	}

	private void Apply(DialogueSpeakerPresentation presentation, string text)
	{
		// The runtime mounts the UI before Game.Initialize. Resolve the active MOD on first use.
		if (!_frameLoaded)
		{
			var texture = AssetResolver.LoadTexture("misc/dialogue_frame") ?? _frame.Texture;
			_frame.Texture = texture;
			_frame.PatchMarginLeft = Mathf.RoundToInt(texture.GetWidth() * 0.45f);
			_frame.PatchMarginRight = Mathf.RoundToInt(texture.GetWidth() * 0.35f);
			_frameLoaded = true;
		}
		UpdateLayout();
		var hasSpeaker = !string.IsNullOrWhiteSpace(presentation.DisplayName);

		if (presentation.StandingPortrait is not null)
		{
			_avatarBox.Visible = false;
			_avatarBox.SetAvatarTexture(null);
			_portraitView.ShowPortrait(presentation.StandingPortrait, instant: Skipping);
		}
		else
		{
			_portraitView.Clear();
			_avatarBox.Visible = presentation.AvatarTexture is not null;
			_avatarBox.SetAvatarTexture(presentation.AvatarTexture);
		}

		_speakerLabel.Visible = hasSpeaker;
		_speakerLabel.Text = presentation.DisplayName;
		_contentLabel.Text = text;
		_skipButton.Text = "跳过";
		BuildPages();
		ShowPage(0);
	}

	private void BuildPages()
	{
		_pages.Clear();
		_contentLabel.VisibleCharacters = -1;
		_contentLabel.Position = Vector2.Zero;
		_contentLabel.Size = _contentViewport.Size;
		var lineCount = _contentLabel.GetLineCount();
		var characterCount = _contentLabel.GetTotalCharacterCount();
		var firstLine = 0;
		while (firstLine < lineCount)
		{
			var offset = _contentLabel.GetLineOffset(firstLine);
			var nextLine = firstLine + 1;
			while (nextLine < lineCount &&
				_contentLabel.GetLineOffset(nextLine) - offset + _contentLabel.GetLineHeight(nextLine)
				<= _contentViewport.Size.Y)
			{
				nextLine++;
			}

			var start = firstLine == 0 ? 0 : _contentLabel.GetLineRange(firstLine).X;
			var end = nextLine < lineCount ? _contentLabel.GetLineRange(nextLine).X : characterCount;
			_pages.Add(new DialoguePage(offset, start, end));
			firstLine = nextLine;
		}

		if (_pages.Count == 0)
		{
			_pages.Add(new DialoguePage(0, 0, 0));
		}

		// Keep one shaped document so BBCode spans and wrapping survive page changes.
		_contentLabel.Size = new Vector2(_contentViewport.Size.X,
			Math.Max(_contentViewport.Size.Y, _contentLabel.GetContentHeight()));
	}

	private void ShowPage(int index)
	{
		_pageIndex = index;
		_readingPosition = _pages[index].Start;
		_contentLabel.Position = new Vector2(0, -_pages[index].Offset);

		if (_completionSource is null || _pages[index].End == _pages[index].Start)
		{
			RevealCurrentPage();
			return;
		}

		if (global::Game.Godot.Game.Settings.DialogueTypewriterEnabled)
		{
			StartTypewriter();
			return;
		}

		RevealCurrentPage();
	}

	private void OnAdvanceGuiInput(InputEvent @event)
	{
		if (!IsAdvanceInput(@event))
		{
			return;
		}

		Advance();
		AcceptEvent();
	}

	private static bool IsAdvanceInput(InputEvent @event) =>
		@event is InputEventMouseButton
		{
			Pressed: true,
			ButtonIndex: MouseButton.Left
		};

	private void StartTypewriter()
	{
		_typewriterProgress = 0d;
		_typewriterTargetCharacters = _pages[_pageIndex].End - _pages[_pageIndex].Start;
		_contentLabel.VisibleCharacters = _pages[_pageIndex].Start;
		_isTyping = true;
		SetProcess(true);
	}

	private void RevealCurrentPage()
	{
		_isTyping = false;
		SetProcess(false);
		_contentLabel.VisibleCharacters = _pages.Count == 0 ? 0 : _pages[_pageIndex].End;
	}

	private void Advance()
	{
		if (!Visible || _completionSource is null || _completionSource.Task.IsCompleted)
		{
			return;
		}

		if (_isTyping)
		{
			RevealCurrentPage();
			return;
		}

		if (_pageIndex + 1 < _pages.Count)
		{
			ShowPage(_pageIndex + 1);
			return;
		}

		Complete();
	}

	private void RequestSkip()
	{
		_isSkipping = true;
		Complete();
	}

	public void StopSkipping() => _isSkipping = false;

	private void Complete()
	{
		RevealCurrentPage();
		_completionSource?.TrySetResult(true);
	}

	public void ResetImmediate()
	{
		var completion = _completionSource;
		_completionSource = null;
		PresentationVersion += 1;
		StopSkipping();
		HidePanel();
		completion?.TrySetCanceled();
	}

	public override void _ExitTree()
	{
		_completionSource?.TrySetCanceled();
		_completionSource = null;
	}

	public void HidePanel()
	{
		RevealCurrentPage();
		Hide();
		_portraitView.Clear();
		_avatarBox.SetAvatarTexture(null);
	}
}
