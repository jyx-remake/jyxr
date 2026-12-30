using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.Loader;

namespace Game.Application.Mods;

internal sealed class ModAssemblyLoadContext : AssemblyLoadContext
{
    private static readonly HashSet<string> Shared = new(StringComparer.OrdinalIgnoreCase)
    {
        "Game.Core", "Game.Application", "Game.Content", "Game.Expressions", "Game.Presentation",
        "Game.StoryDsl", "GodotSharp", "GodotSharpEditor", "engine-free-rpg"
    };

    private readonly ModContext _mod;
    private readonly string[] _directories;
    private readonly Dictionary<string, string> _entries = new(StringComparer.OrdinalIgnoreCase);

    public ModAssemblyLoadContext(ModContext mod, IReadOnlyList<string> paths)
        : base($"Mod:{mod.ModId}", isCollectible: true)
    {
        _mod = mod;
        _directories = paths.Select(path => Path.GetDirectoryName(path)!).Distinct().ToArray();
    }

    public Assembly LoadEntry(string path) => LoadFile(path, null);

    protected override Assembly? Load(AssemblyName name)
    {
        if (name.Name is not { Length: > 0 } id) return null;
        // Godot loads the entire game into its own PluginLoadContext, not necessarily Default.
        if (Shared.Contains(id))
            return GetLoadContext(typeof(IModModule).Assembly)!.LoadFromAssemblyName(name);
        if (id.Contains('/') || id.Contains('\\') || id.Contains(':'))
            throw new FileLoadException($"Invalid dependency name '{id}'.");
        var matches = _directories.Select(dir => Path.Combine(dir, id + ".dll"))
            .Where(File.Exists).ToArray();
        return matches.Length switch
        {
            0 => null,
            1 => LoadFile(matches[0], id),
            _ => throw new FileLoadException($"Ambiguous dependency '{id}' for mod '{_mod.ModId}': {string.Join(", ", matches)}")
        };
    }

    internal static (string Id, byte[] Bytes) Inspect(ModContext mod, string path, string? dependency = null)
    {
        var label = $"Mod '{mod.ModId}' assembly '{path}'";
        if (!File.Exists(path)) throw new FileNotFoundException($"{label} was not found.", path);
        var root = Path.GetFullPath(mod.ModDirectoryPath);
        var relative = Path.GetRelativePath(root, path);
        var current = root;
        foreach (var part in relative.Split(Path.DirectorySeparatorChar).Prepend("."))
        {
            if (part == "..") throw new FileLoadException($"{label} escapes the MOD directory.");
            current = Path.Combine(current, part);
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new FileLoadException($"{label} uses a link at '{current}'.");
        }

        try
        {
            var bytes = File.ReadAllBytes(path);
            using var stream = new MemoryStream(bytes, writable: false);
            string id;
            using (var pe = new PEReader(stream, PEStreamOptions.LeaveOpen))
            {
                if (!pe.HasMetadata) throw new BadImageFormatException("Managed metadata required.");
                var reader = pe.GetMetadataReader();
                if (!reader.IsAssembly) throw new BadImageFormatException("Expected an assembly.");
                id = reader.GetString(reader.GetAssemblyDefinition().Name);
            }
            if (Shared.Contains(id) || dependency != null && !StringComparer.OrdinalIgnoreCase.Equals(dependency, id))
                throw new FileLoadException($"{label} has reserved or mismatched identity '{id}'.");
            return (id, bytes);
        }
        catch (BadImageFormatException error)
        {
            throw new BadImageFormatException($"{label} is invalid: {error.Message}", error);
        }
    }

    private Assembly LoadFile(string path, string? dependency)
    {
        var (id, bytes) = Inspect(_mod, path, dependency);
        lock (_entries)
        {
            if (_entries.TryGetValue(id, out var first))
            {
                if (first != path) throw new FileLoadException($"Assembly '{path}' duplicates '{id}' in '{first}'.");
                return Assemblies.Single(a => a.GetName().Name == id);
            }
            using var stream = new MemoryStream(bytes, writable: false);
            var loaded = LoadFromStream(stream);
            _entries.Add(id, path);
            return loaded;
        }
    }
}
