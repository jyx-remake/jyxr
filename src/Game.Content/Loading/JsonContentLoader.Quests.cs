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
            ValidateParticipants(repository, quest.CharacterIds, owner);
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var stage in quest.Stages!)
            {
                Ensure(stage is not null && !string.IsNullOrWhiteSpace(stage.Id) && ids.Add(stage.Id),
                    $"{owner} has a missing or duplicate stage id '{stage?.Id}'.");
                var at = $"{owner} stage '{stage!.Id}'";
                Ensure(stage.InBook || stage.Status == QuestStatus.Available,
                    $"{at} can only set inBook to false for an available stage.");
                Ensure(!string.IsNullOrWhiteSpace(stage.Text) && Enum.IsDefined(stage.Status) &&
                    (stage.Category is null || Enum.IsDefined(stage.Category.Value)) &&
                    (stage.Title is null || !string.IsNullOrWhiteSpace(stage.Title)), $"{at} has invalid text, category or status.");
                Ensure(stage.TimeKey is null || !string.IsNullOrWhiteSpace(stage.TimeKey), $"{at} has an empty timeKey.");
                ValidateParticipants(repository, stage.CharacterIds, at);
                ValidateDestination(repository, stage, at);
                Ensure(stage.JournalText is null || !string.IsNullOrWhiteSpace(stage.JournalText),
                    $"{at} has empty journalText.");
                Ensure(stage.Hints is not null, $"{at} needs a hints array.");
                foreach (var hint in stage.Hints!)
                {
                    Ensure(!string.IsNullOrWhiteSpace(hint?.Text), $"{at} has an empty hint.");
                    if (hint!.When is { } gate) ValidateQuestExpression(repository, gate.Root, at);
                }
                if (stage.When is { } when) ValidateQuestExpression(repository, when.Root, at);
                Ensure(stage.Objectives is not null, $"{at} needs an objectives array.");
                var objectives = new HashSet<string>(StringComparer.Ordinal);
                foreach (var goal in stage.Objectives!)
                {
                    Ensure(goal is not null && !string.IsNullOrWhiteSpace(goal.Text) &&
                        (goal.DoneText is null || !string.IsNullOrWhiteSpace(goal.DoneText)) &&
                        (goal.Done is null) != (goal.Count is null) && goal.Target > 0 &&
                        (goal.Done is null || goal.Target == 1), $"{at} needs objective text, either done or count, and a positive target.");
                    ValidateQuestExpression(repository, (goal!.Count ?? goal.Done!).Root, at);
                    ValidateDestination(repository, goal, at);
                    Ensure(goal.Id is null || !string.IsNullOrWhiteSpace(goal.Id) && objectives.Add(goal.Id),
                        $"{at} has an empty or duplicate objective id.");
                    Ensure(goal.JournalText is null || goal.Id is not null && !string.IsNullOrWhiteSpace(goal.JournalText),
                        $"{at} needs a stable objective id and non-empty journalText.");
                }
            }
        }
    }

    private static void ValidateParticipants(InMemoryContentRepository repo, IReadOnlyList<string> ids, string owner)
    {
        Ensure(ids is not null, $"{owner} needs a characterIds array.");
        foreach (var id in ids!)
            Ensure(!string.IsNullOrWhiteSpace(id) && repo.Characters.ContainsKey(id),
                $"{owner} references missing character '{id}'.");
    }

    private static void ValidateDestination(InMemoryContentRepository repo, QuestDestination target, string owner)
    {
        Ensure(target.MapId is not null || target.LocationId is null, $"{owner} needs mapId for locationId.");
        if (target.StoryId is { } story)
        {
            Ensure(repo.StorySegments.ContainsKey(story), $"{owner} references missing story '{story}'.");
            Ensure(repo.Maps.Values.Any(m => (target.MapId is null || m.Id == target.MapId) &&
                m.Locations.Any(l => (target.LocationId is null || l.Id == target.LocationId) &&
                    l.Events.Any(e => e.StaticStoryId == story))),
                $"{owner} has no matching map event for story '{story}'.");
        }
        if (target.MapId is not { } mapId) return;
        Ensure(repo.Maps.TryGetValue(mapId, out var map), $"{owner} references missing map '{mapId}'.");
        Ensure(target.LocationId is null || map!.Locations.Any(x => x.Id == target.LocationId),
            $"{owner} references missing location '{mapId}/{target.LocationId}'.");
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
                    "purchased_count" => repo.Shops.TryGetValue(id, out var shop) &&
                        call.Arguments.Count == 2 && (!TryGetLiteralString(call.Arguments[1], out var product) ||
                        shop.Products.Any(p => p.Id == product)),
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
        if (call.Name is not ("quest_set" or "quest_clear" or "quest_track")) return;
        var count = call.Name == "quest_set" ? 2 : 1;
        Ensure(call.Arguments.Count == count, $"{owner} '{call.Name}' expects {count} arguments.");
        if (!TryGetLiteralString(call.Arguments[0], out var id)) return;
        Ensure(repo.Quests.TryGetValue(id, out var quest), $"{owner} references missing quest '{id}'.");
        if (count == 2 && TryGetLiteralString(call.Arguments[1], out var stage))
            Ensure(quest!.Stages.Any(s => s.Id == stage), $"{owner} references missing quest stage '{id}/{stage}'.");
    }
}
