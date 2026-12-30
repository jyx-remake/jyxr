using Game.Application;
using Game.Godot.Resources;
using Godot;

namespace Game.Godot.Audio;

public partial class AudioManager : Node
{
	private const string SfxBusName = "SFX";
	// Leave room for UI sounds and for the mixer to release interrupted tails.
	private const int MaxContinuousSfx = 6;
	private readonly List<long> _continuousSfx = new(MaxContinuousSfx);

	public static AudioManager Instance { get; private set; } = null!;

	private AudioStreamPlayer _bgmPlayer = null!;
	private AudioStreamPlayer _bgmAlternate = null!;
	private Tween? _crossfade;
	private AudioStreamPlayer _sfxPlayer = null!;
	private AudioStreamPlayer _voicePlayer = null!;
	private object? _voiceOwner;
	private int _voicePriority;
	private int _backingBus;
	private Tween? _duck;
	private AudioStreamPlaybackPolyphonic _sfxPlayback = null!;
	private string? _currentBgmReference;
	private string[] _bgmPlaylist = [];
	private int _lastPlaylistIndex = -1;
	private int _bgmSuspensionCount;
	private bool _bgmPausedBeforeSuspension;

	public override void _Ready()
	{
		_bgmPlayer = GetNode<AudioStreamPlayer>("%BgmPlayer");
		_bgmAlternate = GetNode<AudioStreamPlayer>("%BgmAlternate");
		_sfxPlayer = GetNode<AudioStreamPlayer>("%SfxPlayer");
		_voicePlayer = GetNode<AudioStreamPlayer>("%VoicePlayer");
		_voicePlayer.Finished += OnVoiceFinished;
		_backingBus = AudioServer.GetBusIndex("Backing");
		if (_backingBus < 0) throw new InvalidOperationException("Missing Backing audio bus.");
		foreach (var player in new[] { _bgmPlayer, _bgmAlternate })
			player.Finished += () =>
			{
				if (player == _bgmPlayer && !player.Playing) OnBgmPlayerFinished();
			};
		InitializeSfxPlayback();
		Instance = this;
	}

	public void PlayBgm(string? reference)
	{
		if (string.IsNullOrWhiteSpace(reference))
		{
			return;
		}

		if (PlayResolvedBgm(reference.Trim()))
		{
			_bgmPlaylist = [];
			_lastPlaylistIndex = -1;
		}
	}

	public void PlayBgm(IReadOnlyList<string> references)
	{
		ArgumentNullException.ThrowIfNull(references);

		var normalizedReferences = references
			.Where(static reference => !string.IsNullOrWhiteSpace(reference))
			.Select(static reference => reference.Trim())
			.Distinct(StringComparer.Ordinal)
			.ToArray();

		if (normalizedReferences.Length == 0)
		{
			return;
		}

		if (normalizedReferences.Length == 1)
		{
			PlayBgm(normalizedReferences[0]);
			return;
		}

		if (_bgmPlaylist.SequenceEqual(normalizedReferences) && _bgmPlayer.Playing) return;
		PlayNext(normalizedReferences);
	}

	public void StopBgm()
	{
		_bgmPlaylist = [];
		_lastPlaylistIndex = -1;
		_currentBgmReference = null;
		FinishCrossfade();
		_bgmPlayer.Stop();
		_bgmPlayer.Stream = null;
	}

	public IDisposable SuspendBgm()
	{
		if (_bgmSuspensionCount == 0)
		{
			FinishCrossfade();
			_bgmPausedBeforeSuspension = _bgmPlayer.StreamPaused;
		}

		_bgmSuspensionCount += 1;
		_bgmPlayer.StreamPaused = true;
		return new BgmSuspension(this);
	}

	// One foreground voice. Resolve before replacing the current player so missing clips never interrupt it.
	public bool TryPlayVoice(object owner, string reference, int priority)
	{
		var settings = Game.UserSettings.Current;
		if (!settings.VoiceEnabled || settings.VoiceVolume <= 0 ||
			(_voicePlayer.Playing && priority <= _voicePriority)) return false;
		var stream = AssetResolver.LoadAudio(reference);
		if (stream is null) return false;

		_voicePlayer.Stop();
		_voicePlayer.Stream = stream;
		_voiceOwner = owner;
		_voicePriority = priority;
		_voicePlayer.Play();
		SetDucking(true);
		return true;
	}

	public IDisposable? PlayDialogue(string? lineId)
	{
		if (lineId is null || !Game.Config.Voices.Dialogue.TryGetValue(lineId, out var clip)) return null;
		var lease = new DialogueLease(this);
		return TryPlayVoice(lease, clip, int.MaxValue) ? lease : null;
	}

	private sealed class DialogueLease(AudioManager manager) : IDisposable
	{
		public void Dispose() => manager.StopVoice(this);
	}

	public void StopVoice(object? owner = null)
	{
		if (_voiceOwner is null || (owner != null && !ReferenceEquals(owner, _voiceOwner))) return;
		_voicePlayer.Stop();
		OnVoiceFinished();
	}

	private void OnVoiceFinished()
	{
		if (_voicePlayer.Playing) return;
		_voicePlayer.Stream = null;
		_voiceOwner = null;
		SetDucking(false);
	}

	private void SetDucking(bool active)
	{
		_duck?.Kill();
		_duck = CreateTween().SetIgnoreTimeScale();
		_duck.TweenMethod(Callable.From<float>(db => AudioServer.SetBusVolumeDb(_backingBus, db)),
			AudioServer.GetBusVolumeDb(_backingBus), active ? -5f : 0f, active ? 0.08 : 0.28);
	}

	public override void _ExitTree()
	{
		_voiceOwner = null;
		if (GodotObject.IsInstanceValid(_bgmPlayer)) StopBgm();
		if (GodotObject.IsInstanceValid(_voicePlayer))
		{
			_voicePlayer.Stop();
			_voicePlayer.Stream = null;
		}
		if (GodotObject.IsInstanceValid(_sfxPlayer)) _sfxPlayer.Stop();
		_continuousSfx.Clear();
		_sfxPlayback?.Dispose();
		_duck?.Kill();
		if (_backingBus > 0) AudioServer.SetBusVolumeDb(_backingBus, 0);
	}

	public void PlaySfx(string? reference, bool limitConcurrency = false)
	{
		if (string.IsNullOrWhiteSpace(reference) || !Game.UserSettings.Current.SfxEnabled ||
			Game.UserSettings.Current.SfxVolume <= 0)
		{
			return;
		}

		var stream = AssetResolver.LoadAudio(reference);
		if (stream is null)
		{
			return;
		}

		if (limitConcurrency && _continuousSfx.Count >= MaxContinuousSfx)
		{
			_continuousSfx.RemoveAll(id => !_sfxPlayback.IsStreamPlaying(id));
			if (_continuousSfx.Count >= MaxContinuousSfx)
			{
				_sfxPlayback.StopStream(_continuousSfx[0]);
				_continuousSfx.RemoveAt(0);
			}
		}

		var playbackId = _sfxPlayback.PlayStream(stream, bus: SfxBusName);
		if (playbackId == AudioStreamPlaybackPolyphonic.InvalidId)
		{
			Game.Logger.Warning($"SFX polyphony exhausted, dropped sound: {reference}");
		}
		else if (limitConcurrency)
		{
			_continuousSfx.Add(playbackId);
		}
	}

	private void OnBgmPlayerFinished()
	{
		if (_bgmPlaylist.Length > 0)
		{
			PlayNext(_bgmPlaylist);
			return;
		}

		if (!string.IsNullOrWhiteSpace(_currentBgmReference))
		{
			PlayResolvedBgm(_currentBgmReference);
		}
	}

	private void PlayNext(string[] tracks)
	{
		// Try each candidate at most once, keeping the previous playlist if the new one is unusable.
		var previous = ReferenceEquals(tracks, _bgmPlaylist)
			? _lastPlaylistIndex : Array.IndexOf(tracks, _currentBgmReference);
		var start = Random.Shared.Next(tracks.Length);
		for (var offset = 0; offset <= tracks.Length; offset++)
		{
			var index = (start + offset) % tracks.Length;
			if (offset == tracks.Length)
			{
				if (previous < 0) break;
				index = previous;
			}
			else if (index == previous) continue;
			if (!PlayResolvedBgm(tracks[index])) continue;
			_bgmPlaylist = tracks;
			_lastPlaylistIndex = index;
			return;
		}
	}

	private void FinishCrossfade()
	{
		_crossfade?.Kill();
		_crossfade = null;
		_bgmAlternate.Stop();
		_bgmAlternate.Stream = null;
		_bgmPlayer.VolumeDb = 0;
	}

	private bool PlayResolvedBgm(string reference)
	{
		if (_currentBgmReference == reference && _bgmPlayer.Playing)
		{
			return true;
		}

		var stream = AssetResolver.LoadAudio(reference);
		if (stream is null) return false;

		var fade = _bgmPlayer.Playing && _bgmSuspensionCount == 0;
		var oldLevel = _bgmPlayer.VolumeLinear;
		FinishCrossfade();
		if (fade)
		{
			(_bgmPlayer, _bgmAlternate) = (_bgmAlternate, _bgmPlayer);
			_bgmAlternate.VolumeLinear = oldLevel;
			_bgmPlayer.VolumeLinear = 0.001f;
		}
		_currentBgmReference = reference;
		_bgmPlayer.Stream = stream;
		_bgmPlayer.Play();
		_bgmPlayer.StreamPaused = _bgmSuspensionCount > 0;
		if (fade)
		{
			_crossfade = CreateTween().SetIgnoreTimeScale().SetParallel();
			_crossfade.TweenProperty(_bgmAlternate, "volume_linear", 0.001f, 0.45);
			_crossfade.TweenProperty(_bgmPlayer, "volume_linear", 1f, 0.45);
			_crossfade.Finished += FinishCrossfade;
		}
		Game.Logger.Info($"Playing BGM: {reference}");
		return true;
	}

	private void ResumeBgm(BgmSuspension suspension)
	{
		if (!suspension.TryDispose())
		{
			return;
		}

		_bgmSuspensionCount -= 1;
		if (_bgmSuspensionCount == 0)
		{
			_bgmPlayer.StreamPaused = _bgmPausedBeforeSuspension;
		}
	}

	private void InitializeSfxPlayback()
	{
		if (_sfxPlayer.Stream is not AudioStreamPolyphonic)
		{
			throw new InvalidOperationException("SfxPlayer must use an AudioStreamPolyphonic stream.");
		}

		_sfxPlayer.Play();
		_sfxPlayback = _sfxPlayer.GetStreamPlayback() as AudioStreamPlaybackPolyphonic
			?? throw new InvalidOperationException("SfxPlayer playback is not AudioStreamPlaybackPolyphonic.");
	}

	private sealed class BgmSuspension(AudioManager owner) : IDisposable
	{
		private bool _isDisposed;

		public void Dispose() => owner.ResumeBgm(this);

		public bool TryDispose()
		{
			if (_isDisposed)
			{
				return false;
			}

			_isDisposed = true;
			return true;
		}
	}
}
