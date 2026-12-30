using Game.Application;
using Game.Application.Mods;
using Game.Content.Loading;
using Game.Core.Model;
using Game.Godot.Persistence;
using Game.Godot.Resources;
using Game.Godot.Settings;
using Game.Godot.Story;
using Game.Godot.UI;
using Game.Godot.UI.Battle;
using Game.Presentation.Battle;
using Godot;
using ApplicationGameSession = Game.Application.GameSession;
using DiagnosticLogger = Game.Application.IDiagnosticLogger;

namespace Game.Godot;

public static class GameRuntimeBootstrap
{
	private const string RuntimeRootName = "__GameRuntime";
	private const string WorldScenePath = "res://autoload/world.tscn";
	private const string UIRootScenePath = "res://autoload/ui_root.tscn";
	private const string AudioManagerScenePath = "res://autoload/audio_manager.tscn";

	private static DiagnosticLogger? _logger;
	private static ModLoadout? _activeModLoadout;
	private static ModRuntimeHost? _activeRuntimeHost;
	internal static bool RequiresLauncherRestart { get; private set; }

	public static ModLoadout ActiveModLoadout =>
		_activeModLoadout ?? throw new InvalidOperationException("No active mod loadout has been bootstrapped.");

	public static void Initialize(ModLoadout modLoadout, SceneTree sceneTree)
	{
		ArgumentNullException.ThrowIfNull(modLoadout);
		ArgumentNullException.ThrowIfNull(sceneTree);
		if (RequiresLauncherRestart)
			throw new InvalidOperationException("请先返回启动器，再加载新的 MOD 组合。");

		var logger = EnsureLogger();
		var contentInputs = modLoadout.ModsInLoadOrder
			.Select((mod, index) => new ModContentInput(mod.ModId, mod.ModDirectoryPath, index == 0,
				modLoadout.GetContentDependencies(mod)))
			.ToArray();
		var settingsStore = new LocalUserSettingsStore(modLoadout.StoragePaths.SettingsPath, logger);
		var settings = settingsStore.LoadOrDefault();
		var userSettings = new UserSettingsService(settingsStore, settings);
		var profileStore = new LocalProfileStore(modLoadout.StoragePaths.ProfilePath, logger);
		var profile = profileStore.LoadOrEmpty().Restore();
		var runtimeServices = ModRuntimeRegistry.CreateDefault();
		runtimeServices.Register<IBattleVoiceDirectorFactory>(new DefaultBattleVoiceDirectorFactory());
		runtimeServices.Register<IBattlePresentationDirectorFactory>(new DefaultBattlePresentationDirectorFactory());
		runtimeServices.Register(new BattleVisualLayers());
		runtimeServices.Register<IBattleVisualPresenterFactory>(new DefaultBattleVisualPresenterFactory());
		LoadedModContent loadedContent = null!;
		var candidate = ModRuntimeHost.LoadWithContent(
			modLoadout,
			effects =>
			{
				loadedContent = new JsonContentLoader { BattleEffects = effects }.LoadModContent(contentInputs);
				foreach (var warning in loadedContent.Report.Warnings) logger.Warning(warning.Message);
				return (loadedContent.Repository, loadedContent.Config);
			},
			runtimeServices,
			logger,
			allowCodeAssemblies: !OS.HasFeature("ios"));
		ApplicationGameSession session;
		try
		{
			session = BuildSession(loadedContent.Repository, logger, loadedContent.Config, profile, candidate.Services);
			// From here on a failed launch can leave process-wide resources behind.
			RequiresLauncherRestart = true;
			LoadResourcePacks(modLoadout, logger);
			AssetResolver.InitializeMedia(modLoadout.ModsInLoadOrder.Select(static mod => mod.ModDirectoryPath));
			EnsureRuntimeNodes(sceneTree);
			Game.Initialize(session, modLoadout, userSettings, logger);
		}
		catch
		{
			candidate.Dispose();
			throw;
		}

		_activeRuntimeHost = candidate;
		_activeModLoadout = modLoadout;
		userSettings.ApplyCurrent();
		World.Instance.Persistence.Bind(session, profileStore, userSettings);
		BindUiToSession(session);
	}

	private static ApplicationGameSession BuildSession(
		InMemoryContentRepository repository,
		DiagnosticLogger logger,
		GameConfig config,
		GameProfile profile,
		ModRuntimeRegistry runtimeServices)
	{
		config = runtimeServices.ResolveConfig(config);
		var state = new NewGameStateFactory(repository, config, profileProvider: () => profile).Create(config.InitialPartyCharacterIds);
		return new ApplicationGameSession(
			state,
			repository,
			new GodotStoryRuntimeHost(),
			logger,
			profile,
			config,
			runtimeServices: runtimeServices);
	}

	private static DiagnosticLogger EnsureLogger() =>
		_logger ??= new GodotDiagnosticLogger(GD.Print, GD.PushWarning, GD.PushError);

	private static void LoadResourcePacks(ModLoadout modLoadout, DiagnosticLogger logger)
	{
		var cache = OS.HasFeature("android") ? new AndroidPackCache(logger) : null;
		foreach (var modContext in modLoadout.ModsInLoadOrder)
		{
			foreach (var packFilePath in modContext.PackFilePaths)
			{
				var cached = cache?.Prepare(packFilePath);
				if (cached is not null && !ProjectSettings.LoadResourcePack(cached, replaceFiles: true))
				{
					logger.Warning($"Cannot mount cached pack for '{packFilePath}', retrying from source.");
					cached = null;
				}
				if (cached is null && !ProjectSettings.LoadResourcePack(packFilePath, replaceFiles: true))
				{
					throw new InvalidOperationException(
						$"Failed to load resource pack '{packFilePath}' from mod '{modContext.ModId}'.");
				}

				logger.Info($"Loaded resource pack from mod '{modContext.ModId}': {cached ?? packFilePath}");
			}
		}
		cache?.RemoveUnused();
	}

	private static void BindUiToSession(ApplicationGameSession session)
	{
		UIRoot.Instance.BindSessionEvents(session);
		World.Instance.GetNode<WorldEventCoordinator>("%WorldEventCoordinator").Bind(session);
		World.Instance.AutoSave.Bind(session);
		World.Instance.PlayTime.Bind(session);
	}

	private static void EnsureRuntimeNodes(SceneTree sceneTree)
	{
		var root = sceneTree.Root.GetNodeOrNull<Node>(RuntimeRootName);
		if (root is not null)
		{
			return;
		}

		root = new Node { Name = RuntimeRootName };
		var window = sceneTree.Root;
		var autoQuit = sceneTree.AutoAcceptQuit;
		void OnClose() => RequestQuit(sceneTree);
		sceneTree.AutoAcceptQuit = false;
		window.CloseRequested += OnClose;
		root.TreeExiting += () =>
		{
			window.CloseRequested -= OnClose;
			sceneTree.AutoAcceptQuit = autoQuit;
			Shutdown();
		};
		sceneTree.Root.AddChild(root);
		root.AddChild(InstantiateRequired(WorldScenePath, "World"));
		root.AddChild(InstantiateRequired(UIRootScenePath, "UIRoot"));
		root.AddChild(InstantiateRequired(AudioManagerScenePath, "AudioManager"));
	}

	internal static void ReturnToLauncher(SceneTree tree)
	{
		// Godot mounts PCKs process-wide. A scene change cannot undo replaced res:// paths.
		string[] args = OS.HasFeature("editor")
			? ["--path", ProjectSettings.GlobalizePath("res://")]
			: [];
		OS.SetRestartOnExit(true, args);
		RequestQuit(tree);
	}

	// Let the scene tree drain node frees and audio playback before the native engine shuts down.
	public static void RequestQuit(SceneTree tree)
	{
		var runtime = tree.Root.GetNodeOrNull<Node>(RuntimeRootName);
		if (runtime == null)
		{
			tree.Quit();
			return;
		}
		if (runtime.IsQueuedForDeletion()) return;
		runtime.TreeExited += () =>
		{
			// AudioServer releases queued playbacks on its own mixing thread.
			var started = Time.GetTicksMsec();
			var lastMix = AudioServer.GetTimeSinceLastMix();
			var mixes = 0;
			tree.ProcessFrame += Drain;
			void Drain()
			{
				var elapsed = AudioServer.GetTimeSinceLastMix();
				if (elapsed < lastMix) mixes++;
				lastMix = elapsed;
				if (mixes < 4 && Time.GetTicksMsec() - started < 350) return;
				tree.ProcessFrame -= Drain;
				tree.Quit();
			}
		};
		runtime.QueueFree();
	}

	private static void Shutdown()
	{
		var host = _activeRuntimeHost;
		_activeRuntimeHost = null;
		_activeModLoadout = null;
		host?.Dispose();
	}

	private static Node InstantiateRequired(string scenePath, string description)
	{
		var scene = GD.Load<PackedScene>(scenePath)
			?? throw new InvalidOperationException($"Runtime scene could not be loaded: {scenePath}");
		return scene.Instantiate() as Node
			?? throw new InvalidOperationException($"Runtime scene root must be Node: {description}");
	}
}
