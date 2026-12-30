using Game.Application.Mods;
using Game.Godot.UI.Battle;
using Godot;
using GodotFileAccess = global::Godot.FileAccess;

namespace Game.Godot;

internal sealed class ModLauncherRuntime(ProjectDataRoot dataRoot)
{
	private readonly ModRegistry _registry = new(dataRoot);
	private readonly LauncherSettingsStore _settings = new(dataRoot.LauncherSettingsPath);
	private readonly ModArchiveImporter _importer = new(dataRoot);

	public (IReadOnlyList<ModContext> Mods, LauncherSettingsRecord Settings) Scan() =>
		(_registry.DiscoverMods(), _settings.LoadOrEmpty());

	public IReadOnlyList<string> ImportArchive(string path)
	{
		// Android's system picker returns content:// URIs; System.IO cannot open them.
		using var source = GodotFileAccess.Open(path, GodotFileAccess.ModeFlags.Read)
			?? throw new IOException($"无法读取所选 ZIP：{GodotFileAccess.GetOpenError()}");
		Directory.CreateDirectory(dataRoot.LauncherDirectoryPath);
		var archivePath = Path.Combine(dataRoot.LauncherDirectoryPath, $"archive-{Guid.NewGuid():N}.zip");
		using var archive = new FileStream(archivePath, FileMode.CreateNew, System.IO.FileAccess.ReadWrite,
			FileShare.None, bufferSize: 81920, FileOptions.DeleteOnClose);
		while (true)
		{
			var buffer = source.GetBuffer(1024 * 1024);
			if (buffer.Length == 0) break;
			archive.Write(buffer);
		}
		if (source.GetError() is not (Error.Ok or Error.FileEof))
			throw new IOException("读取 ZIP 文件失败。");
		archive.Position = 0;
		return _importer.Import(archive);
	}

	public void Start(ModLoadout loadout, SceneTree tree)
	{
		GameRuntimeBootstrap.Initialize(loadout, tree);
		if (OS.GetCmdlineUserArgs().Contains("--battle-preview") &&
			Game.Session.RuntimeServices.TryGet<IBattlePreview>(out var preview))
		{
			var root = new Control { Name = "BattlePreview" };
			root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
			var board = Resources.AssetResolver.LoadBattleBoard().Instantiate<BattleBoardView>();
			root.AddChild(board);
			root.Ready += () => preview.Open(root, board);
			var error = tree.ChangeSceneToNode(root);
			if (error != Error.Ok)
			{
				root.Free();
				throw new InvalidOperationException($"Cannot start battle preview: {error}");
			}
			return;
		}
		_settings.Save(new LauncherSettingsRecord(
			LauncherSettingsRecord.CurrentVersion,
			loadout.PrimaryMod.ModId,
			loadout.AddonMods.Select(static mod => mod.ModId).ToArray()));
		GameFlow.EnterMainMenu(tree);
	}
}
