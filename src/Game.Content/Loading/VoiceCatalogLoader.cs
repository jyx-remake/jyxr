using System.Text.Json;
using Game.Core.Model;

namespace Game.Content.Loading;

public static class VoiceCatalogLoader
{
    public static void Load(VoiceCatalog catalog, IReadOnlyList<ModContentInput> inputs)
    {
        foreach (var input in inputs)
        {
            var path = Path.Combine(input.DataDirectoryPath, "voices.json");
            if (!File.Exists(path)) continue;
            try
            {
                var pack = JsonSerializer.Deserialize<VoiceCatalog>(File.ReadAllText(path), JsonContentLoader.ContentJson);
                if (pack?.Dialogue is null || pack.Speakers is null || pack.Profiles is null)
                    throw new JsonException("Expected non-null voice maps.");

                Merge(pack.Dialogue, catalog.Dialogue);
                Merge(pack.Speakers, catalog.Speakers);
                foreach (var (id, cues) in pack.Profiles)
                {
                    if (string.IsNullOrWhiteSpace(id) || cues is null)
                        throw new JsonException("Invalid voice profile.");
                    if (!catalog.Profiles.TryGetValue(id, out var target))
                        catalog.Profiles[id] = target = new(StringComparer.Ordinal);
                    foreach (var (cue, clips) in cues)
                    {
                        if (!(cue is "attack" or "hurt" or "defeat" or "legend" ||
                              cue.StartsWith("skill:", StringComparison.Ordinal) && cue.Length > 6 ||
                              cue.StartsWith("speech:", StringComparison.Ordinal) && cue.Length > 7) ||
                            clips is not { Length: > 0 } || clips.Any(string.IsNullOrWhiteSpace))
                            throw new JsonException($"Invalid cue '{id}/{cue}' or empty clip list.");
                        target[cue] = clips.Distinct(StringComparer.Ordinal).ToArray();
                    }
                }
            }
            catch (JsonException ex)
            {
                throw new ContentLoadException($"Invalid voice pack '{path}': {ex.Message}", ex);
            }
        }

        foreach (var (speaker, profile) in catalog.Speakers)
            if (!catalog.Profiles.ContainsKey(profile))
                throw new ContentLoadException($"Voice profile '{profile}' for '{speaker}' is missing.");
    }

    private static void Merge(Dictionary<string, string> source, Dictionary<string, string> target)
    {
        foreach (var (id, value) in source)
        {
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(value))
                throw new JsonException($"Invalid voice mapping '{id}'.");
            target[id] = value;
        }
    }
}
