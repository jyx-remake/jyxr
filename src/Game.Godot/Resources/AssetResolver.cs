using Game.Application;
using Game.Content.Loading;
using Game.Core.Definitions;
using Game.Core.Model.Character;
using Game.Core.Story;
using Godot;
using System.IO;

namespace Game.Godot.Resources;

public static class AssetResolver
{
	private const string AssetsDirectoryPath = "res://assets";
	private const string AnimationDirectoryPath = "res://assets/animation";
	private const long DesktopTextureBudgetBytes = 256L * 1024 * 1024;
	private const long MobileTextureBudgetBytes = 128L * 1024 * 1024;
	private const int MaximumFailureEntries = 1024;
	private static ExternalMediaCatalog _externalMedia = new([]);
	private static TextureCache _textureCache = new(DesktopTextureBudgetBytes);
	private static readonly Dictionary<(MediaAssetKind Kind, string Reference), string> SourcesByReference = [];
	private static readonly HashSet<(MediaAssetKind AssetKind, string Key, MediaFailureKind Kind)> MediaFailures = [];
	private static readonly Queue<(MediaAssetKind AssetKind, string Key, MediaFailureKind Kind)> RecentFailures = [];
	private static readonly HashSet<string> SilentStandingMisses = new(StringComparer.Ordinal);
	private static readonly Dictionary<string, Task<Texture2D?>> BackgroundLoads = new(StringComparer.Ordinal);

	public static void InitializeMedia(IEnumerable<string> modDirectoriesInLoadOrder, long? cacheBudgetBytes = null)
	{
		var catalog = new ExternalMediaCatalog(modDirectoriesInLoadOrder);
		var defaultBudget = Game.IsMobilePlatform ? MobileTextureBudgetBytes : DesktopTextureBudgetBytes;
		var cache = new TextureCache(cacheBudgetBytes ?? defaultBudget);
		_externalMedia = catalog;
		_textureCache.Dispose();
		_textureCache = cache;
		SourcesByReference.Clear();
		MediaFailures.Clear();
		RecentFailures.Clear();
		SilentStandingMisses.Clear();
		BackgroundLoads.Clear();
		RegisterTextureCacheMonitors();
	}

	private static string? ResolveTextureSource(string? reference, bool optional)
	{
		if (string.IsNullOrWhiteSpace(reference))
		{
			return null;
		}

		var normalizedReference = reference.Trim();
		if (optional && SilentStandingMisses.Contains($"tex|{normalizedReference}"))
		{
			return null;
		}
		var source = ResolveMediaPath(normalizedReference, MediaAssetKind.Texture, optional);
		if (optional && source is null)
		{
			SilentStandingMisses.Add($"tex|{normalizedReference}");
		}
		if (source is null || MediaFailures.Contains((MediaAssetKind.Texture, source, MediaFailureKind.Source)))
		{
			return null;
		}

		return source;
	}

	public static Texture2D? LoadTexture(string? reference)
	{
		var source = ResolveTextureSource(reference, optional: false);
		return source is null ? null : LoadResolvedTexture(source);
	}

	private static Texture2D? LoadResolvedTexture(string source)
	{
		if (_textureCache.TryGet(source, out var cached))
		{
			return cached;
		}

		var isImported = source.StartsWith("res://", StringComparison.Ordinal);
		var texture = isImported
			? ResourceLoader.Load<Texture2D>(source)
			: LoadExternalTexture(source);
		if (texture is null)
		{
			RememberMediaFailure(MediaAssetKind.Texture, source, MediaFailureKind.Source);
			Game.Logger.Warning($"Texture could not be loaded: {source}");
			return null;
		}

		_textureCache.Add(source, texture);
		return texture;
	}

	private static string? ResolveMediaPath(string reference, MediaAssetKind assetKind, bool optional = false)
	{
		var key = (assetKind, reference);
		if (SourcesByReference.TryGetValue(key, out var cached))
		{
			return cached;
		}

		if (MediaFailures.Contains((assetKind, reference, MediaFailureKind.Reference)))
		{
			return null;
		}

		var resolution = MediaReferenceResolver.Resolve(reference, assetKind, Game.ContentRepository);
		if (!resolution.IsSuccess)
		{
			if (optional) return null;
			Game.Logger.Warning($"{assetKind} reference could not be resolved: '{reference}'. {resolution.Error}");
			RememberMediaFailure(assetKind, reference, MediaFailureKind.Reference);
			return null;
		}

		var candidates = MediaReferenceResolver.GetCandidateAssetPaths(resolution.AssetPath!, assetKind);
		var externalPath = _externalMedia.Resolve(candidates)?.Replace('\\', '/');
		var source = externalPath ?? candidates
			.Select(path => $"{AssetsDirectoryPath}/{path}")
			.FirstOrDefault(static path => ResourceLoader.Exists(path));
		if (source is null)
		{
			if (optional) return null;
			Game.Logger.Warning($"{assetKind} reference '{reference}' does not exist. Candidate paths: {string.Join(", ", candidates)}");
			RememberMediaFailure(assetKind, reference, MediaFailureKind.Reference);
			return null;
		}

		SourcesByReference.Add(key, source);
		return source;
	}

	private static void RememberMediaFailure(MediaAssetKind assetKind, string key, MediaFailureKind kind)
	{
		var failure = (assetKind, key, kind);
		if (!MediaFailures.Add(failure))
		{
			return;
		}

		RecentFailures.Enqueue(failure);
		while (RecentFailures.Count > MaximumFailureEntries)
		{
			MediaFailures.Remove(RecentFailures.Dequeue());
		}
	}

	private static void RegisterTextureCacheMonitors()
	{
		if (Performance.HasCustomMonitor("assets/texture_cache/retained_bytes"))
		{
			return;
		}

		Performance.AddCustomMonitor("assets/texture_cache/retained_bytes", Callable.From(() => _textureCache.RetainedBytes));
		Performance.AddCustomMonitor("assets/texture_cache/budget_bytes", Callable.From(() => _textureCache.BudgetBytes));
		Performance.AddCustomMonitor("assets/texture_cache/retained_groups", Callable.From(() => _textureCache.RetainedGroupCount));
		Performance.AddCustomMonitor("assets/texture_cache/sources", Callable.From(() => _textureCache.SourceCount));
		Performance.AddCustomMonitor("assets/texture_cache/hits", Callable.From(() => _textureCache.Hits));
		Performance.AddCustomMonitor("assets/texture_cache/weak_hits", Callable.From(() => _textureCache.WeakHits));
		Performance.AddCustomMonitor("assets/texture_cache/source_loads", Callable.From(() => _textureCache.Loads));
		Performance.AddCustomMonitor("assets/texture_cache/evictions", Callable.From(() => _textureCache.Evictions));
	}

	private static Texture2D? LoadExternalTexture(string path)
	{
		using var image = new Image();
		var error = DecodeExternalImage(image, path);
		if (error != Error.Ok)
		{
			Game.Logger.Warning($"Failed to load external texture '{path}': {error}");
			return null;
		}

		return ImageTexture.CreateFromImage(image);
	}

	private static Error DecodeExternalImage(Image image, string path)
	{
		var error = image.Load(path);
		if (error == Error.Ok) TransparentEdges.Fix(image);
		return error;
	}

	internal static Task PrepareExternalTextureAsync(string reference, Func<bool> isCurrent) =>
		PrepareTextureAsync(reference, isCurrent, externalOnly: true);

	internal static async Task<Texture2D?> PrepareBackgroundAsync(string? reference)
	{
		var source = ResolveTextureSource(reference, optional: false);
		if (source is null) return null;
		if (_textureCache.TryGet(source, out var cached)) return cached;
		if (BackgroundLoads.TryGetValue(source, out var pending)) return await pending;

		// Prefetch and display share one request. Only consumers own presentation
		// cancellation: a second screen may still need the same image.
		var cache = _textureCache;
		var load = source.StartsWith("res://", StringComparison.Ordinal)
			? LoadImportedBackgroundAsync(source, cache)
			: LoadExternalBackgroundAsync(source, cache);
		if (load.IsCompleted) return await load;
		BackgroundLoads.Add(source, load);
		try { return await load; }
		finally
		{
			if (cache == _textureCache) BackgroundLoads.Remove(source);
		}
	}

	private static async Task<Texture2D?> LoadExternalBackgroundAsync(string source, TextureCache cache)
	{
		// Build an unpublished texture. RenderingServer handles the native upload;
		// only the main thread touches the cache and scene nodes.
		var texture = await Task.Run(() =>
		{
			using var image = new Image();
			return DecodeExternalImage(image, source) == Error.Ok ? ImageTexture.CreateFromImage(image) : null;
		});
		if (cache != _textureCache)
		{
			texture?.Dispose();
			throw new OperationCanceledException();
		}
		if (cache.TryGet(source, out var existing))
		{
			texture?.Dispose();
			return existing;
		}
		if (texture is null)
		{
			RememberMediaFailure(MediaAssetKind.Texture, source, MediaFailureKind.Source);
			Game.Logger.Warning($"Failed to load background '{source}'.");
			return null;
		}
		cache.Add(source, texture);
		return texture;
	}

	private static async Task<Texture2D?> LoadImportedBackgroundAsync(string source, TextureCache cache)
	{
		if (ResourceLoader.GetCachedRef(source) is Texture2D existing)
		{
			cache.Add(source, existing);
			return existing;
		}
		var tree = (SceneTree)Engine.GetMainLoop();
		if (ResourceLoader.LoadThreadedRequest(source, "Texture2D") != Error.Ok) return null;
		while (ResourceLoader.LoadThreadedGetStatus(source) == ResourceLoader.ThreadLoadStatus.InProgress)
			await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
		var loaded = ResourceLoader.LoadThreadedGet(source) as Texture2D;
		if (cache != _textureCache) throw new OperationCanceledException();
		if (cache.TryGet(source, out var cached)) return cached;
		if (loaded is not null) cache.Add(source, loaded);
		return loaded;
	}

	internal static Task PrefetchSceneAsync(StorySceneHint hint) =>
		PrefetchBackgroundAsync(hint.Kind switch
		{
			StorySceneKind.Background => hint.Id,
			StorySceneKind.Map when Game.ContentRepository.TryGetMap(hint.Id, out var map) => map.Picture,
			StorySceneKind.Battle when Game.ContentRepository.TryGetBattle(hint.Id, out var battle) => battle.Background,
			_ => null
		});

	internal static async Task PrefetchBackgroundAsync(string? reference)
	{
		try { await PrepareBackgroundAsync(reference); }
		catch (OperationCanceledException) { }
		catch (Exception error) { Game.Logger.Warning($"Could not prefetch background '{reference}': {error.Message}"); }
	}

	private static async Task<Texture2D?> PrepareTextureAsync(
		string? reference, Func<bool> isCurrent, bool optional = false, bool externalOnly = false)
	{
		var source = ResolveTextureSource(reference, optional);
		if (source is null) return null;
		if (source.StartsWith("res://", StringComparison.Ordinal))
			return externalOnly ? null : LoadResolvedTexture(source);
		var cache = _textureCache;
		if (cache.TryGet(source, out var cached)) return cached;
		return await DecodeTextureAsync(source, cache, isCurrent);
	}

	private static async Task<Texture2D?> DecodeTextureAsync(string source, TextureCache cache, Func<bool> isCurrent)
	{
		// Only the private image crosses threads. Texture upload and cache access stay on the main thread.
		using var image = new Image();
		var error = await Task.Run(() => DecodeExternalImage(image, source));
		if (!isCurrent() || cache != _textureCache) throw new OperationCanceledException();
		if (cache.TryGet(source, out var cached)) return cached;
		if (error != Error.Ok)
		{
			RememberMediaFailure(MediaAssetKind.Texture, source, MediaFailureKind.Source);
			Game.Logger.Warning($"Failed to load external texture '{source}': {error}");
			return null;
		}
		var texture = ImageTexture.CreateFromImage(image);
		cache.Add(source, texture);
		return texture;
	}

	public static AudioStream? LoadAudio(string? reference)
	{
		if (string.IsNullOrWhiteSpace(reference))
		{
			return null;
		}

		var source = ResolveMediaPath(reference.Trim(), MediaAssetKind.Audio);
		if (source is null || MediaFailures.Contains((MediaAssetKind.Audio, source, MediaFailureKind.Source)))
		{
			return null;
		}

		if (ResourceLoader.GetCachedRef(source) is AudioStream cached)
		{
			return cached;
		}

		var isImported = source.StartsWith("res://", StringComparison.Ordinal);
		var stream = isImported ? ResourceLoader.Load<AudioStream>(source) : LoadExternalAudio(source);
		if (stream is null)
		{
			RememberMediaFailure(MediaAssetKind.Audio, source, MediaFailureKind.Source);
			Game.Logger.Warning($"Audio reference '{reference}' could not be loaded. Resolved path: {source}");
			return null;
		}

		if (!isImported)
		{
			stream.TakeOverPath(source);
		}

		return stream;
	}

	private static AudioStream? LoadExternalAudio(string path) => Path.GetExtension(path).ToLowerInvariant() switch
	{
		".ogg" => AudioStreamOggVorbis.LoadFromFile(path),
		".mp3" => AudioStreamMP3.LoadFromFile(path),
		".wav" => AudioStreamWav.LoadFromFile(path),
		_ => null,
	};

	public static VideoStream? LoadVideo(string? reference) =>
		LoadMedia<VideoStream>(reference, MediaAssetKind.Video);

	public static string? ResolveCharacterPortraitReferenceByCharacterId(string? characterId)
	{
		if (string.IsNullOrWhiteSpace(characterId))
		{
			return null;
		}

		return TryGetCharacterById(characterId.Trim(), out var definition)
			? definition.Portrait
			: null;
	}

	public static string? ResolveCharacterModelId(CharacterInstance character)
	{
		ArgumentNullException.ThrowIfNull(character);
		return character.ResolvedModelId ?? character.Model ?? character.Definition.Model;
	}

	public static AnimationLibrary? LoadCombatantAnimation(string? modelId) =>
		LoadAnimationLibrary(modelId, "combatant");

	public static PackedScene LoadBattleBoard() =>
		ResourceLoader.Load<PackedScene>("res://scenes/ui/battle/battle_board_view.tscn")
			?? throw new InvalidOperationException("Missing battle board scene.");

	public static PackedScene? LoadBattleEffectScene(string id)
	{
		var path = $"res://assets/battle-effects/{id}.tscn";
		if (!string.IsNullOrEmpty(id) && id.Split('/').All(segment => segment.Length > 0 &&
			segment.All(c => char.IsLetterOrDigit(c) || c is '-' or '_')) &&
			ResourceLoader.Exists(path)) return ResourceLoader.Load<PackedScene>(path);
		Game.Logger.Warning($"Invalid or missing battle effect scene '{id}'.");
		return null;
	}

	public static AnimationLibrary? LoadSkillAnimation(string? animationId) =>
		LoadAnimationLibrary(animationId, "skill");

	internal static Task<AnimationLibrary?> PrepareSkillAnimationAsync(string? animationId, SceneTree tree) =>
		PrepareAnimationAsync(animationId, "skill", tree);

	internal static Task<AnimationLibrary?> PrepareCombatantAnimationAsync(string modelId, SceneTree tree) =>
		PrepareAnimationAsync(modelId, "combatant", tree);

	private static async Task<AnimationLibrary?> PrepareAnimationAsync(string? animationId, string category, SceneTree tree)
	{
		var path = ResolveAnimationLibraryPath(animationId, category);
		if (path is null) return null;
		if (ResourceLoader.GetCachedRef(path) is AnimationLibrary library) return library;
		if (ResourceLoader.LoadThreadedRequest(path, "AnimationLibrary") != Error.Ok) return null;

		// Drain every accepted request, even if the initiating battle has since ended.
		while (ResourceLoader.LoadThreadedGetStatus(path) == ResourceLoader.ThreadLoadStatus.InProgress)
			await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
		return ResourceLoader.LoadThreadedGet(path) as AnimationLibrary;
	}

	public static string ResolveCharacterName(string characterId)
	{
		if (Game.PartyService.TryFindAllMember(characterId, out var character))
		{
			return character.Name;
		}

		if (Game.ContentRepository.TryGetCharacter(characterId, out var definition))
		{
			return definition.Name;
		}

		return characterId;
	}

	public static (string DisplayName, Texture2D? Portrait) ResolveSpeakerPresentation(string? speaker)
	{
		var normalizedSpeaker = speaker?.Trim() ?? string.Empty;
		if (string.IsNullOrWhiteSpace(normalizedSpeaker))
		{
			return (string.Empty, null);
		}

		if (Game.PartyService.TryFindAllMember(normalizedSpeaker, out var character))
		{
			return (character.Name, LoadTexture(character.Portrait));
		}

		if (TryGetCharacterByIdOrName(normalizedSpeaker, out var definition))
		{
			return (definition.Name, LoadTexture(definition.Portrait));
		}

		return (normalizedSpeaker, null);
	}

	internal static async Task<DialogueSpeakerPresentation> PrepareDialogueAsync(
		string? speaker,
		string? expression,
		Func<bool> isCurrent)
	{
		expression = string.IsNullOrWhiteSpace(expression) ? null : expression.Trim();
		var normalizedSpeaker = speaker?.Trim() ?? string.Empty;
		if (string.IsNullOrWhiteSpace(normalizedSpeaker))
		{
			return new DialogueSpeakerPresentation(string.Empty, null, null);
		}

		string displayName;
		string? characterId = null;
		string? portraitRef = null;
		StandingPortraitDefinition? explicitStanding = null;

		if (Game.PartyService.TryFindAllMember(normalizedSpeaker, out var character))
		{
			displayName = character.Name;
			characterId = character.Id;
			portraitRef = character.Portrait;
			explicitStanding = character.Definition.StandingPortrait;
		}
		else if (TryGetCharacterByIdOrName(normalizedSpeaker, out var definition))
		{
			displayName = definition.Name;
			characterId = definition.Id;
			portraitRef = definition.Portrait;
			explicitStanding = definition.StandingPortrait;
		}
		else
		{
			displayName = normalizedSpeaker;
		}

		var standing = await ResolveStandingPortraitAsync(characterId, portraitRef, explicitStanding, expression, isCurrent);
		if (standing is not null)
		{
			return new DialogueSpeakerPresentation(displayName, null, standing);
		}

		return new DialogueSpeakerPresentation(displayName, await PrepareTextureAsync(portraitRef, isCurrent), null);
	}

	private static async Task<ResolvedGodotStandingPortrait?> ResolveStandingPortraitAsync(
		string? characterId,
		string? portraitRef,
		StandingPortraitDefinition? explicitDefinition,
		string? expression,
		Func<bool> isCurrent)
	{
		foreach (var spec in ExplicitCandidates(explicitDefinition, expression))
		{
			var offset = new Vector2((float)spec.OffsetX, (float)spec.OffsetY);
			var scale = (float)spec.Scale;
			var cacheKey = $"explicit|{spec.Kind}|{spec.Asset}|{spec.Expression}|{spec.Breathing}|{spec.OffsetX}|{spec.OffsetY}|{spec.Scale}|{spec.FlipX}|{spec.Sheet?.Columns}|{spec.Sheet?.Rows}|{spec.Sheet?.FrameCount}|{spec.Sheet?.Fps}|{spec.Sheet?.Loop}";

			if (spec.Kind == StandingPortraitKind.Scene)
			{
				var scene = TryLoadStandingScene(spec.Asset, logOnFailure: true);
				if (scene is not null)
				{
					return new ResolvedGodotStandingPortrait(
						cacheKey,
						StandingPortraitKind.Scene,
						null,
						scene,
						null,
						false,
						offset,
						scale,
						spec.FlipX,
						spec.Expression);
				}
			}
			else
			{
				var texture = await PrepareTextureAsync(spec.Asset, isCurrent);
				if (texture is not null)
				{
					return new ResolvedGodotStandingPortrait(
						cacheKey,
						spec.Kind,
						texture,
						null,
						spec.Sheet,
						spec.Breathing,
						offset,
						scale,
						spec.FlipX,
						spec.Expression);
				}
			}
		}

		if (characterId is null && portraitRef is null)
		{
			return null;
		}

		var candidateKeys = StandingPortraitConventionResolver.GetCandidateKeys(
			characterId,
			portraitRef,
			Game.ContentRepository);
		if (candidateKeys.Count == 0)
		{
			return null;
		}

		var lookupEntries = StandingPortraitConventionResolver.GetCandidateLookupEntries(candidateKeys, expression);
		foreach (var entry in lookupEntries)
		{
			if (entry.Kind == StandingPortraitKind.Scene)
			{
				var scene = TryLoadStandingScene(entry.Reference, logOnFailure: false);
				if (scene is not null)
				{
					var cacheKey = $"auto|Scene|{entry.Reference}|{entry.Expression}";
					return new ResolvedGodotStandingPortrait(
						cacheKey,
						StandingPortraitKind.Scene,
						null,
						scene,
						null,
						false,
						Vector2.Zero,
						1f,
						false,
						entry.Expression);
				}
			}
			else
			{
				var texture = await PrepareTextureAsync(entry.Reference, isCurrent, optional: true);
				if (texture is not null)
				{
					var cacheKey = $"auto|Texture|{entry.Reference}|{entry.Expression}";
					return new ResolvedGodotStandingPortrait(
						cacheKey,
						StandingPortraitKind.Texture,
						texture,
						null,
						null,
						true,
						Vector2.Zero,
						1f,
						false,
						entry.Expression);
				}
			}
		}

		return null;
	}

	private static IEnumerable<ResolvedStandingPortraitSpec> ExplicitCandidates(
		StandingPortraitDefinition? definition, string? expression)
	{
		if (definition is null) yield break;
		var selected = definition.Resolve(expression);
		yield return selected;
		if (selected.Expression is not null)
		{
			var fallback = definition.Resolve();
			if (fallback.Asset != selected.Asset || fallback.Kind != selected.Kind)
			{
				yield return fallback;
			}
		}
	}

	private static PackedScene? TryLoadStandingScene(string reference, bool logOnFailure)
	{
		var resourcePath = StandingPortraitConventionResolver.ResolveSceneResourcePath(reference);
		if (resourcePath is null)
		{
			if (logOnFailure)
			{
				Game.Logger.Warning($"Standing scene reference is invalid: '{reference}'.");
			}
			return null;
		}

		if (!logOnFailure && SilentStandingMisses.Contains($"scn|{resourcePath}"))
		{
			return null;
		}

		if (!ResourceLoader.Exists(resourcePath))
		{
			if (logOnFailure)
			{
				Game.Logger.Warning($"Standing scene resource does not exist: '{resourcePath}'.");
			}
			else
			{
				SilentStandingMisses.Add($"scn|{resourcePath}");
			}
			return null;
		}

		var scene = ResourceLoader.Load<PackedScene>(resourcePath);
		if (scene is null)
		{
			if (logOnFailure)
			{
				Game.Logger.Warning($"Standing scene resource could not be loaded as PackedScene: '{resourcePath}'.");
			}
			else
			{
				SilentStandingMisses.Add($"scn|{resourcePath}");
			}
		}

		return scene;
	}

	private static T? LoadMedia<T>(
		string? reference,
		MediaAssetKind assetKind)
		where T : Resource
	{
		if (string.IsNullOrWhiteSpace(reference))
		{
			return null;
		}

		var resourcePath = ResolveMediaPath(reference, assetKind);
		if (resourcePath is null || MediaFailures.Contains((assetKind, resourcePath, MediaFailureKind.Source)))
		{
			return null;
		}

		var resource = ResourceLoader.Load<T>(resourcePath);
		if (resource is null)
		{
			RememberMediaFailure(assetKind, resourcePath, MediaFailureKind.Source);
			Game.Logger.Warning(
				$"{assetKind} reference '{reference}' could not be loaded as {typeof(T).Name}. Resolved path: {resourcePath}");
		}

		return resource;
	}

	private static string? ResolveAnimationPath(string path)
	{
		if (Path.HasExtension(path))
		{
			return ResourceLoader.Exists(path) ? path : null;
		}

		foreach (var extension in new[] { ".tres", ".res" })
		{
			var candidate = $"{path}{extension}";
			if (ResourceLoader.Exists(candidate))
			{
				return candidate;
			}
		}

		return null;
	}

	private static AnimationLibrary? LoadAnimationLibrary(string? resourceId, string category)
	{
		var path = ResolveAnimationLibraryPath(resourceId, category);
		return path is null ? null : ResourceLoader.Load<AnimationLibrary>(path);
	}

	private static string? ResolveAnimationLibraryPath(string? resourceId, string category)
	{
		if (string.IsNullOrWhiteSpace(resourceId))
		{
			return null;
		}

		var normalizedResourceId = resourceId.Trim();
		var resourcePath = normalizedResourceId.StartsWith("res://", StringComparison.Ordinal)
			? ResolveAnimationPath(normalizedResourceId)
			: ResolveAnimationPath($"{AnimationDirectoryPath}/{category}/{normalizedResourceId}");
		if (resourcePath is null)
		{
			Game.Logger.Warning($"AnimationLibrary resource does not exist: {normalizedResourceId}");
			return null;
		}

		return resourcePath;
	}

	private static bool TryGetCharacterById(string characterId, out CharacterDefinition definition)
	{
		if (Game.ContentRepository.TryGetCharacter(characterId, out var resolvedDefinition))
		{
			definition = resolvedDefinition;
			return true;
		}

		definition = null!;
		return false;
	}

	private static bool TryGetCharacterByIdOrName(string idOrName, out CharacterDefinition definition)
	{
		if (TryGetCharacterById(idOrName, out definition))
		{
			return true;
		}

		if (Game.ContentRepository is InMemoryContentRepository repository)
		{
			foreach (var candidate in repository.Characters.Values)
			{
				if (!string.Equals(candidate.Name, idOrName, StringComparison.Ordinal))
				{
					continue;
				}

				definition = candidate;
				return true;
			}
		}

		definition = null!;
		return false;
	}

	private enum MediaFailureKind
	{
		Reference,
		Source,
	}
}

public sealed record ResolvedGodotStandingPortrait(
	string CacheKey,
	StandingPortraitKind Kind,
	Texture2D? Texture,
	PackedScene? Scene,
	StandingPortraitSheetDefinition? Sheet,
	bool Breathing,
	Vector2 Offset,
	float Scale,
	bool FlipX,
	string? Expression);

public sealed record DialogueSpeakerPresentation(
	string DisplayName,
	Texture2D? AvatarTexture,
	ResolvedGodotStandingPortrait? StandingPortrait);
