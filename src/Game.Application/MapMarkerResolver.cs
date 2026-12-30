using Game.Core.Abstractions;
using Game.Core.Definitions;
using Game.Core.Model;

namespace Game.Application;

public enum MapMarkerKind { Tracked, Available, Active }
public sealed record MapMarker(MapMarkerKind Kind, string Title, string Objective, string Destination);

/// <summary>Static links give direction only. Never evaluate map event conditions or roll an encounter here.</summary>
public sealed class MapMarkerResolver
{
    private readonly IContentRepository _content;
    private readonly Dictionary<string, HashSet<string>> _parents = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<QuestTarget>> _stories = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Target, bool Regional), Dictionary<string, int>> _distances = new();
    private readonly List<(QuestTarget Target, MapMarker Marker)> _directions = [];

    internal MapMarkerResolver(IContentRepository content)
    {
        _content = content;
        foreach (var map in content.GetMaps())
        foreach (var location in map.Locations)
        foreach (var entry in location.Events)
        {
            if (entry.StaticMapId is { } id)
            {
                if (!_parents.TryGetValue(id, out var parents)) _parents[id] = parents = [];
                parents.Add(map.Id);
            }
            else if (entry.StaticStoryId is { } story)
            {
                if (!_stories.TryGetValue(story, out var targets)) _stories[story] = targets = [];
                targets.Add(new(map.Id, location.Id, story));
            }
        }
    }

    internal void Update(IEnumerable<QuestEntry> entries)
    {
        _directions.Clear();
        foreach (var quest in entries.OrderBy(e => e.Id, StringComparer.Ordinal))
        foreach (var (target, text) in quest.Directions())
        foreach (var place in Expand(target))
        {
            var kind = quest.Tracked ? MapMarkerKind.Tracked :
                quest.Status == QuestStatus.Available ? MapMarkerKind.Available : MapMarkerKind.Active;
            _directions.Add((place, quest.InBook
                ? new MapMarker(kind, quest.Title, text, Describe(place))
                : new MapMarker(kind, "", quest.Text, "")));
        }
    }

    public IEnumerable<string> Destinations(QuestEntry entry) =>
        entry.Directions().SelectMany(d => Expand(d.Target)).Select(Describe).Distinct(StringComparer.Ordinal);

    private IEnumerable<QuestTarget> Expand(QuestTarget target)
    {
        if (target.StoryId is null) return [target];
        if (!_stories.TryGetValue(target.StoryId, out var places)) return [];
        return places.Where(p => (target.MapId is null || target.MapId == p.MapId)
            && (target.LocationId is null || target.LocationId == p.LocationId));
    }

    private string Describe(QuestTarget target)
    {
        var map = _content.GetMap(target.MapId!);
        var location = map.Locations.FirstOrDefault(l => l.Id == target.LocationId);
        if (location is null) return map.Name;
        var name = location.Name ?? (_content.TryGetCharacter(location.Id, out var person) ? person.Name : location.Id);
        return $"{map.Name} · {name}";
    }

    public MapMarker? Resolve(string mapId, MapLocationDefinition location, MapEventDefinition? selected)
    {
        if (selected is null) return null;
        MapMarker? best = null;
        foreach (var (target, marker) in _directions)
        {
            if (best is not null && best.Kind <= marker.Kind) continue;
            if (target.MapId == mapId)
            {
                if (location.Id != target.LocationId) continue;
                if (target.StoryId is not null && selected.StaticStoryId != target.StoryId) continue;
            }
            else
            {
                if (selected.StaticMapId is not { } next) continue;
                if (marker.Kind == MapMarkerKind.Active && _content.GetMap(mapId).Kind != MapKind.Large) continue;
                var distances = DistancesTo(target.MapId!, regional: marker.Kind == MapMarkerKind.Available);
                if (!distances.TryGetValue(mapId, out int hops) ||
                    !distances.TryGetValue(next, out int remaining) || remaining != hops - 1) continue;
            }
            best = marker;
        }
        return best;
    }

    private Dictionary<string, int> DistancesTo(string target, bool regional)
    {
        if (_distances.TryGetValue((target, regional), out var distances)) return distances;
        distances = new(StringComparer.Ordinal) { [target] = 0 };
        var pending = new Queue<string>();
        pending.Enqueue(target);
        while (pending.TryDequeue(out var map))
        {
            // Keep the world entrance reachable, but never route discovery through it.
            if (regional && _content.GetMap(map).Kind == MapKind.Large) continue;
            if (!_parents.TryGetValue(map, out var parents)) continue;
            foreach (var parent in parents)
                if (distances.TryAdd(parent, distances[map] + 1)) pending.Enqueue(parent);
        }
        return _distances[(target, regional)] = distances;
    }

}
