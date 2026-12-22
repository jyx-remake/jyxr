using Game.Core.Definitions;

namespace Game.Content.Loading;

public sealed partial class JsonContentLoader
{
    private static void ValidateQuests(InMemoryContentRepository repository)
    {
        foreach (var quest in repository.Quests.Values)
        {
            var owner = $"Quest '{quest.Id}'";
            Ensure(!string.IsNullOrWhiteSpace(quest.Title) && Enum.IsDefined(quest.Category),
                $"{owner} has invalid title or category.");
            Ensure(quest.Stages is { Count: > 0 }, $"{owner} must define stages.");
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var stage in quest.Stages!)
            {
                Ensure(stage is not null && !string.IsNullOrWhiteSpace(stage.Id) && ids.Add(stage.Id),
                    $"{owner} has a missing or duplicate stage id '{stage?.Id}'.");
                var at = $"{owner} stage '{stage!.Id}'";
                Ensure(!string.IsNullOrWhiteSpace(stage.Text) && Enum.IsDefined(stage.Status) &&
                    (stage.Category is null || Enum.IsDefined(stage.Category.Value)) &&
                    (stage.Title is null || !string.IsNullOrWhiteSpace(stage.Title)), $"{at} has invalid text, category or status.");
                Ensure(stage.TimeKey is null || !string.IsNullOrWhiteSpace(stage.TimeKey), $"{at} has an empty timeKey.");
                Ensure(stage.MapId is not null || stage.LocationId is null, $"{at} needs mapId for locationId.");
                if (stage.MapId is { } mapId)
                {
                    Ensure(repository.Maps.TryGetValue(mapId, out var map), $"{at} references missing map '{mapId}'.");
                    Ensure(stage.LocationId is null || map!.Locations.Any(x => x.Id == stage.LocationId),
                        $"{at} references missing location '{mapId}/{stage.LocationId}'.");
                }
                if (stage.When is { } when) ValidateQuestExpression(repository, when.Root, at);
                Ensure(stage.Objectives is not null, $"{at} needs an objectives array.");
                foreach (var goal in stage.Objectives!)
                {
                    Ensure(goal is not null && !string.IsNullOrWhiteSpace(goal.Text) &&
                        (goal.DoneText is null || !string.IsNullOrWhiteSpace(goal.DoneText)) &&
                        (goal.Done is null) != (goal.Count is null) && goal.Target > 0 &&
                        (goal.Done is null || goal.Target == 1), $"{at} needs objective text, either done or count, and a positive target.");
                    ValidateQuestExpression(repository, (goal!.Count ?? goal.Done!).Root, at);
                }
            }
        }
    }

    private static void ValidateQuestExpression(InMemoryContentRepository repo, ExpressionSyntax expression, string owner)
    {
        if (expression is CallExpressionSyntax call)
        {
            Ensure(call.Name is not ("chance" or "quest_is"),
                $"{owner} cannot use '{call.Name}' in a quest expression.");
            if (call.Arguments.Count > 0 && TryGetLiteralString(call.Arguments[0], out var id))
            {
                var valid = call.Name switch
                {
                    "story_completed" or "should_finish" or "last_story_is" or "follow_story" => repo.StorySegments.ContainsKey(id),
                    "item_count" => repo.Items.ContainsKey(id),
                    "map_event_completed" => repo.Maps.TryGetValue(id, out var map) &&
                        (call.Arguments.Count != 3 || !TryGetLiteralString(call.Arguments[1], out var loc) ||
                         !TryGetLiteralString(call.Arguments[2], out var evt) ||
                         map.Locations.Any(l => l.Id == loc && l.Events.Any(e => e.Id == evt))),
                    _ => true,
                };
                Ensure(valid, $"{owner} references missing target in '{call.Name}({id})'.");
            }
        }
        IReadOnlyList<ExpressionSyntax> children = expression switch
        {
            CallExpressionSyntax c => c.Arguments,
            ListExpressionSyntax l => l.Items,
            UnaryExpressionSyntax u => [u.Operand],
            BinaryExpressionSyntax b => [b.Left, b.Right],
            ConditionalExpressionSyntax c => [c.Condition, c.WhenTrue, c.WhenFalse],
            _ => [],
        };
        foreach (var child in children) ValidateQuestExpression(repo, child, owner);
    }

    private static void ValidateQuestCommand(InMemoryContentRepository repo, ParsedCall action, string owner)
    {
        var call = action.Root;
        if (call.Name is not ("quest_set" or "quest_clear")) return;
        var count = call.Name == "quest_set" ? 2 : 1;
        Ensure(call.Arguments.Count == count, $"{owner} '{call.Name}' expects {count} arguments.");
        if (!TryGetLiteralString(call.Arguments[0], out var id)) return;
        Ensure(repo.Quests.TryGetValue(id, out var quest), $"{owner} references missing quest '{id}'.");
        if (count == 2 && TryGetLiteralString(call.Arguments[1], out var stage))
            Ensure(quest!.Stages.Any(s => s.Id == stage), $"{owner} references missing quest stage '{id}/{stage}'.");
    }
}
