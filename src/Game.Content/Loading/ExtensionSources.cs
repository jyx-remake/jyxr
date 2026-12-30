using System.Text.Json.Nodes;

namespace Game.Content.Loading;

internal sealed class ExtensionSources(IReadOnlyList<ModContentInput> inputs)
{
    internal sealed record Source(string Mod, string Path);
    private readonly Dictionary<(string, string), Source> _definitions = [];
    private readonly Dictionary<(string, string, string), Source> _patches = [];
    private readonly Dictionary<JsonNode, Source> _written = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<(string, string)> _changed = [];
    private readonly Dictionary<string, ModContentInput> _inputs = inputs.ToDictionary(x => x.ModId);
    private readonly Dictionary<string, IReadOnlyList<string>> _dependencies = [];

    public void Add(string kind, string id, string mod, string path)
    {
        if (kind is "field" or "rule" or "modAction" or "subscription" or "collection" or "view")
        {
            if (!id.StartsWith(mod + ".", StringComparison.Ordinal) || id.Length <= mod.Length + 1)
                throw new ContentLoadException($"{path}: {kind} '{id}' must start with '{mod}.' and have a local name.");
        }
        _definitions[(kind, id)] = new(mod, path);
    }

    public void Remove(string kind, string id) => _definitions.Remove((kind, id));

    public Source Get(string kind, string id) => _definitions[(kind, id)];
    public Source At(string kind, string id, string path) =>
        _patches.GetValueOrDefault((kind, id, path)) ?? Get(kind, id);

    // Resolve positions only after inserts, moves and replacements, before attaching the package array.
    public void IndexWrites(string kind, string id, JsonObject root)
    {
        if (!_changed.Contains((kind, id))) return;
        Visit(root, null);

        void Visit(JsonNode? node, Source? inherited)
        {
            if (node == null) return;
            var writer = _written.GetValueOrDefault(node) ?? inherited;
            if (node is JsonObject obj)
                foreach (var pair in obj) Visit(pair.Value, writer);
            else if (node is JsonArray array)
                foreach (var item in array) Visit(item, writer);
            else if (writer != null)
                _patches[(kind, id, node.GetPath())] = writer;
        }
    }

    public bool CanUse(string from, string to)
    {
        if (from == to) return true;
        if (!_dependencies.TryGetValue(from, out var dependencies))
        {
            var input = _inputs[from];
            var path = Path.Combine(input.ModDirectoryPath, "mod.json");
            dependencies = input.Dependencies ?? (File.Exists(path)
                ? JsonNode.Parse(File.ReadAllText(path))?["dependencies"]?.AsArray()
                    .Select(x => x!.GetValue<string>()).ToArray() : null) ?? [];
            _dependencies.Add(from, dependencies);
        }
        return dependencies.Contains(to);
    }

    public void Patch(string kind, string? id, string path, JsonNode? value, string mod, string description)
    {
        if (id == null) return;
        if (kind == "field" && (Get(kind, id).Mod != mod || path is "" or "/target" or "/type" or "/access"))
            throw new ContentLoadException($"{description}: protected field schema '{id}{path}'.");
        if (kind is not ("map" or "worldTrigger" or "quest" or "modAction" or "rule" or "subscription" or "view")) return;
        if (value == null) return;
        _changed.Add((kind, id));
        _written[value] = new(mod, description);
    }
}
