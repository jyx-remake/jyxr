using Game.Core.Story;
using Game.Application;
using Game.Godot.Resources;
using Godot;

namespace Game.Godot.UI.Story;

internal sealed class StoryPresentationCoordinator(
	StoryDialoguePanel dialogue,
	StoryChoicePanel regularChoices,
	StoryChoicePanel boldChoices,
	StoryIntertitlePanel intertitle,
	StoryVideoPlayer video,
	StoryVisualEffects effects)
{
	private IDisposable? _voice;
	private int _generation;
	private PendingPortrait? _pending;
	private sealed record PendingPortrait(
		DialoguePortraitHint Hint, Func<bool> IsCurrent, Task<DialogueSpeakerPresentation?> Preparation);

	private IDisposable? StartVoice(string? lineId, bool skippable)
	{
		_voice?.Dispose();
		return _voice = skippable && dialogue.Skipping ? null : Game.Audio.PlayDialogue(lineId);
	}

	public async Task ShowDialogueAsync(DialogueContext line, CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested();
		var state = Game.State;
		var generation = _generation;
		bool Current() => generation == _generation && !cancellationToken.IsCancellationRequested &&
			Game.IsInitialized && ReferenceEquals(state, Game.State) &&
			GodotObject.IsInstanceValid(dialogue) && dialogue.IsInsideTree();

		var pending = _pending;
		_pending = null;
		DialogueSpeakerPresentation? presentation = null;
		if (!dialogue.Skipping)
		{
			if (pending is not null && pending.Hint.Speaker == line.Speaker &&
				pending.Hint.Expression == line.Expression && pending.IsCurrent())
				presentation = await pending.Preparation;
			if (!Current()) throw new OperationCanceledException(cancellationToken);
			presentation ??= await AssetResolver.PrepareDialogueAsync(line.Speaker, line.Expression, Current);
			if (!Current()) throw new OperationCanceledException(cancellationToken);
		}

		using var voice = StartVoice(line.VoiceId, skippable: true);
		var showing = dialogue.ShowAsync(presentation, line.Text, cancellationToken);
		if (!showing.IsCompleted && !dialogue.Skipping)
		{
			if (line.NextPortrait is { } hint)
				_pending = new(hint, Current, PrefetchAsync(hint, Current));
			else if (line.NextScene is { } scene)
				_ = AssetResolver.PrefetchSceneAsync(scene);
		}
		await showing;
	}

	private static async Task<DialogueSpeakerPresentation?> PrefetchAsync(DialoguePortraitHint hint, Func<bool> current)
	{
		try
		{
			var result = await AssetResolver.PrepareDialogueAsync(hint.Speaker, hint.Expression, current);
			return current() ? result : null;
		}
		catch (OperationCanceledException) { return null; }
		catch (Exception error)
		{
			if (current()) Game.Logger.Warning($"Portrait prefetch failed for '{hint.Speaker}': {error.Message}");
			return null;
		}
	}

	public Task ShowIntertitleAsync(
		string text,
		string position = "center",
		string mode = "typewriter",
		double speed = 36d,
		CancellationToken cancellationToken = default)
	{
		_voice?.Dispose();
		dialogue.HidePanel();
		regularChoices.HidePanel();
		boldChoices.HidePanel();
		return intertitle.ShowAsync(text, position, mode, speed, cancellationToken);
	}

	public Task ShowVideoAsync(VideoStream stream, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(stream);
		_voice?.Dispose();
		dialogue.HidePanel();
		regularChoices.HidePanel();
		boldChoices.HidePanel();
		intertitle.ResetImmediate();
		return video.PlayAsync(stream, cancellationToken);
	}

	public async Task<int> ShowChoicesAsync(
		string? speaker,
		string prompt,
		IReadOnlyList<string> options,
		ChoiceStyle style = ChoiceStyle.Regular,
		CancellationToken cancellationToken = default, string? voiceId = null)
	{
		cancellationToken.ThrowIfCancellationRequested();
		dialogue.StopSkipping();
		using var voice = StartVoice(voiceId, skippable: false);
		return await ShowChoicesCoreAsync(speaker, prompt, options, style, false, cancellationToken)
			?? throw new InvalidOperationException("A required choice must return a selection.");
	}

	public Task<int?> ShowCancelableChoicesAsync(
		string? speaker,
		string prompt,
		IReadOnlyList<string> options,
		ChoiceStyle style = ChoiceStyle.Regular,
		CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested();
		dialogue.StopSkipping();
		_voice?.Dispose();
		_voice = null;
		return ShowChoicesCoreAsync(speaker, prompt, options, style, true, cancellationToken);
	}

	private Task<int?> ShowChoicesCoreAsync(
		string? speaker,
		string prompt,
		IReadOnlyList<string> options,
		ChoiceStyle style,
		bool allowCancel,
		CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(options);
		if (options.Count == 0 && !allowCancel)
		{
			throw new InvalidOperationException("Choices cannot be empty.");
		}

		dialogue.HidePanel();
		regularChoices.HidePanel();
		boldChoices.HidePanel();

		var dialog = GetStoryChoicePanel(style);
		return dialog.ShowAsync(speaker, prompt, options, allowCancel, cancellationToken);
	}

	private StoryChoicePanel GetStoryChoicePanel(ChoiceStyle style) => style switch
	{
		ChoiceStyle.Regular => regularChoices,
		ChoiceStyle.Bold => boldChoices,
		_ => throw new ArgumentOutOfRangeException(nameof(style), style, "Unsupported story choice style."),
	};

	public void Reset()
	{
		_generation++;
		_pending = null;
		_voice?.Dispose();
		_voice = null;
		dialogue.ResetImmediate();
		regularChoices.HidePanel();
		boldChoices.HidePanel();
		video.ResetImmediate();
		intertitle.ResetImmediate();
		effects.ResetImmediate();
	}
}
