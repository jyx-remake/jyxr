using Game.Application.Mods;

if (args.Length < 2)
{
    Console.Error.WriteLine("ModCheck <data-root> <game-id> [addon-id ...] [--no-code]");
    return 2;
}

try
{
    var root = ProjectDataRoot.FromPath(Path.GetFullPath(args[0]));
    var allowCode = !args.Contains("--no-code");
    var ids = args.Skip(2).Where(x => x != "--no-code").ToArray();
    var mods = Directory.EnumerateDirectories(root.ModsDirectoryPath)
        .Where(path => File.Exists(Path.Combine(path, ModManifest.FileName)))
        .Select(path => ModRegistry.LoadMod(root, path)).ToArray();
    var loadout = new ModLoadoutResolver(mods).Resolve(args[1], ids);
    ModPluginPreflight.Validate(loadout, allowCode);
    foreach (var mod in loadout.ModsInLoadOrder)
    {
        var mode = mod.AssemblyFilePaths.Count == 0 ? "data" : allowCode ? "code" : "fallback";
        Console.WriteLine($"{mod.ModId}@{mod.Manifest.Version} {mode} {string.Join(", ", mod.Manifest.Capabilities ?? [])}");
    }
    return 0;
}
catch (Exception error)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}
