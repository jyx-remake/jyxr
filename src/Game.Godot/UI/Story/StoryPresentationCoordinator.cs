using Game.Core.Story;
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

	private IDisposable? StartVoice(string? lineId)
	{
		_voice?.Dispose();
		return _voice = dialogue.Skipping ? null : Game.Audio.PlayDialogue(lineId);
	}

	public async Task ShowDialogueAsync(DialogueContext line, CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested();
		using var voice = StartVoice(line.VoiceId);
		await dialogue.ShowAsync(line.Speaker, line.Text, cancellationToken);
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
		using var voice = StartVoice(voiceId);
		return await ShowChoicesCoreAsync(speaker, prompt, options, style, false, cancellationToken)
			?? throw new InvalidOperationException("A required choice must return a selection.");
	}

	public Task<int?> ShowCancelableChoicesAsync(
		string? speaker,
		string prompt,
		IReadOnlyList<string> options,
		ChoiceStyle style = ChoiceStyle.Regular,
		CancellationToken cancellationToken = default) =>
		ShowChoicesCoreAsync(speaker, prompt, options, style, true, cancellationToken);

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

		dialogue.StopSkipping();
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
