using System.Text.Json;
using Game.Application;
using Game.Content.Loading;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Persistence;
using Game.Core.Serialization;
using Game.StoryDsl;

namespace Game.Tests;

public sealed class QuestBookTests
{
    private const string QuestJson = """
        {
          "id": "lamp", "title": "灯下约", "category": "side",
          "stages": [
            { "id": "kept", "text": "按时抵达", "status": "completed", "when": "has_flag('kept')" },
            { "id": "missed", "text": "过了约定时辰", "status": "missed" },
            { "id": "waiting", "text": "两日后回来", "timeKey": "lamp_due",
              "objectives": [{"text":"收集银两","count":"silver","target":10}] },
            { "id": "heard", "text": "有人在等船", "category": "rumor", "when": "has_flag('heard')" }
          ]
        }
        """;

    private static InMemoryContentRepository Load(string json = QuestJson, string? script = null)
    {
        var quest = JsonSerializer.Deserialize<QuestDefinition>(json, GameJson.Default)!;
        return new JsonContentLoader().LoadFromPackage(new ContentPackage { Quests = [quest] },
            script is null ? null : new Dictionary<string, Game.Core.Story.StoryScript> { ["test"] = StoryCompiler.Compile(script) });
    }

    private static GameSession Create() => new(new GameState(), Load(script: """
        # hear
        set_flag('heard')
        # accept
        set_time_key('lamp_due', 2, 'late')
        quest_set('lamp', 'waiting')
        if quest_is('lamp', 'waiting')
          change_silver(4)
        # late
        quest_set('lamp', 'missed')
        # finish
        set_flag('kept')
        clear_time_key('lamp_due')
        quest_clear('lamp')
        # broken
        quest_set('lamp', 'missed')
        if missing_value
          return
        """));

    [Fact]
    public async Task BranchesUseTheCurrentStateAndOnlyPublishCommittedChanges()
    {
        var s = Create();
        var changes = 0;
        using var subscription = s.Events.Subscribe<QuestBookChangedEvent>(_ => changes++);
        Assert.Empty(s.Quests.Entries);
        await s.StoryService.ExecuteAsync("hear");
        Assert.Equal(QuestCategory.Rumor, Assert.Single(s.Quests.Entries).Category);
        await s.StoryService.ExecuteAsync("accept");
        var active = Assert.Single(s.Quests.Entries);
        Assert.Equal("4/10", active.Progress);
        Assert.Equal(3, active.Deadline!.Day);
        Assert.Equal(2, changes);
        s.Quests.Track("lamp", true);
        Assert.True(Assert.Single(s.Quests.Entries).Tracked);
        var beforeFailure = s.State;
        await Assert.ThrowsAsync<ExpressionEvaluationException>(() => s.StoryService.ExecuteAsync("broken"));
        Assert.NotSame(beforeFailure, s.State);
        Assert.True(s.Quests.IsStage("lamp", "waiting"));
        Assert.True(Assert.Single(s.Quests.Entries).Tracked);
        Assert.Equal(3, changes);
        await s.StoryService.ExecuteAsync("finish");
        var done = Assert.Single(s.Quests.Entries);
        Assert.Equal(QuestStatus.Completed, done.Status);
        Assert.Null(done.Deadline);
        Assert.False(done.Tracked);
        Assert.Equal(4, changes);
    }

    [Fact]
    public async Task SaveRoundTripAndExpirationDoNotLeakAcrossLoads()
    {
        var s = Create();
        var original = s.SaveGameService.CreateSave();
        Assert.Null(original.StoryState!.Quests);
        await s.StoryService.ExecuteAsync("accept");
        s.Quests.Track("lamp", true);
        var json = JsonSerializer.Serialize(s.SaveGameService.CreateSave(), GameJson.Default);
        var saved = JsonSerializer.Deserialize<SaveGame>(json, GameJson.Default)!;
        Assert.DoesNotContain("灯下约", json);
        Assert.False(Assert.Single(s.Quests.Entries).DueSoon);
        s.State.Clock.AdvanceDays(1);
        s.Events.Publish(new ClockChangedEvent());
        Assert.True(Assert.Single(s.Quests.Entries).DueSoon);
        s.State.Clock.AdvanceDays(1);
        Assert.Empty(s.StoryTimeKeyExpirationService.CheckExpired());
        s.State.Clock.AdvanceTimeSlots(1);
        var stale = Assert.Single(s.StoryTimeKeyExpirationService.CheckExpired());
        s.SaveGameService.LoadSave(original);
        Assert.Empty(s.Quests.Entries);
        Assert.False(await s.StoryTimeKeyExpirationService.ExecuteAsync(stale));
        s.SaveGameService.LoadSave(saved);
        Assert.True(Assert.Single(s.Quests.Entries).Tracked);
        s.State.Clock.AdvanceDays(3);
        Assert.True(await s.StoryTimeKeyExpirationService.ExecuteAsync(Assert.Single(s.StoryTimeKeyExpirationService.CheckExpired())));
        Assert.Equal(QuestStatus.Missed, Assert.Single(s.Quests.Entries).Status);
        Assert.False(Assert.Single(s.Quests.Entries).Tracked);
    }

    [Theory]
    [InlineData("has_flag('heard')", "true || chance(0.5)")]
    [InlineData("has_flag('heard')", "quest_is('lamp','waiting')")]
    [InlineData("has_flag('heard')", "story_completed('unknown')")]
    [InlineData("has_flag('heard')", "item_count('unknown') > 0")]
    [InlineData("\"target\":10", "\"target\":0")]
    [InlineData("\"id\": \"kept\"", "\"id\": \"waiting\"")]
    [InlineData("\"text\": \"有人在等船\"", "\"text\": \"test\", \"mapId\": \"unknown\"")]
    public void RejectsInvalidDefinitions(string before, string after)
    {
        var json = QuestJson.Replace(before, after);
        Assert.NotEqual(QuestJson, json);
        Assert.Contains("lamp", Assert.Throws<InvalidOperationException>(() => Load(json)).Message);
    }

    [Theory]
    [InlineData("quest_set('missing','waiting')")]
    [InlineData("quest_set('lamp','other')")]
    [InlineData("quest_clear('lamp','waiting')")]
    public void RejectsInvalidStoryCommands(string command) =>
        Assert.Throws<InvalidOperationException>(() => Load(script: "# intro\n"+command));

    [Theory]
    [InlineData("unknown_query()")]
    [InlineData("123")]
    public void RejectsUnknownOrMistypedQueriesAtSessionCreation(string condition)
    {
        var content = Load(QuestJson.Replace("has_flag('heard')", condition));
        Assert.Throws<InvalidOperationException>(() => new GameSession(new GameState(), content));
    }

    [Fact]
    public async Task TrackingMarksOnlyVisibleTargetsAndDirectEntrancesUntilCompletion()
    {
        var repo = Load(script: "# arrive\nquest_set('lamp','waiting')\n# leave\nquest_set('lamp','kept')");
        var definition = repo.Quests["lamp"];
        repo.Quests["lamp"] = definition with
        {
            Stages = definition.Stages.Select(stage => stage.Id == "waiting"
                ? stage with { MapId = "harbor", LocationId = "pier" } : stage).ToArray()
        };
        var s = new GameSession(new GameState(), repo);
        var pier = new MapLocationDefinition { Id = "pier" };
        var door = new MapLocationDefinition { Id = "gate" };
        var talk = new MapEventDefinition { Id = "talk", Action = new ExpressionParser().ParseCall("story('arrive')", "map test") };
        var enter = new MapEventDefinition { Id = "enter", Action = new ExpressionParser().ParseCall("map('harbor')", "map test") };
        await s.StoryService.ExecuteAsync("arrive");
        Assert.False(s.Quests.Marks("harbor", pier, talk));
        s.Quests.Track("lamp", true);
        Assert.True(s.Quests.Marks("harbor", pier, talk));
        Assert.True(s.Quests.Marks("village", door, enter));
        Assert.False(s.Quests.Marks("harbor", pier, null));
        await s.StoryService.ExecuteAsync("leave");
        Assert.False(s.Quests.Marks("harbor", pier, talk));
    }
}
