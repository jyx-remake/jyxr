using System.Text.Json;
using Game.Application;
using Game.Application.Formatters;
using Game.Content.Loading;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Persistence;
using Game.Core.Serialization;
using Game.Core.Story;
using Game.Presentation.Journal;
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
        Assert.Equal(QuestStatus.Rumor, Assert.Single(s.Quests.Entries).Status);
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
    public void ClearingTheOnlyVisibleStageDoesNotTrackTheNextActivation()
    {
        var session = Create();
        session.Quests.Select("lamp", "waiting");
        session.Quests.Track("lamp", true);
        Assert.True(Assert.Single(session.Quests.Entries).Tracked);
        session.Quests.Select("lamp", null);
        Assert.Empty(session.Quests.Entries);
        Assert.Null(session.SaveGameService.CreateSave().StoryState!.Quests);
        session.Quests.Select("lamp", "waiting");
        Assert.False(Assert.Single(session.Quests.Entries).Tracked);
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
    [InlineData("\"target\":10", "\"target\":10, \"locationId\":\"lost\"")]
    [InlineData("\"target\":10", "\"target\":10, \"storyId\":\"lost\"")]
    [InlineData("\"target\":10", "\"target\":10, \"journalText\":\"arrived\"")]
    [InlineData("\"category\": \"side\"", "\"characterIds\":[\"lost\"]")]
    [InlineData("\"category\": \"rumor\"", "\"hints\":[{\"text\":\"hint\",\"when\":\"chance(0.3)\"}]")]
    [InlineData("\"target\":10", "\"target\":0")]
    [InlineData("\"id\": \"kept\"", "\"id\": \"kept\", \"inBook\": false")]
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
        Assert.Throws<InvalidOperationException>(() => Load(script: "# intro\n" + command));

    [Theory]
    [InlineData("unknown_query()")]
    [InlineData("123")]
    public void RejectsUnknownOrMistypedQueriesAtSessionCreation(string condition)
    {
        var content = Load(QuestJson.Replace("has_flag('heard')", condition));
        Assert.Throws<InvalidOperationException>(() => new GameSession(new GameState(), content));
    }

    [Fact]
    public async Task MultiObjectiveHintsRumorsAndPrivateJournalStepsWorkTogether()
    {
        var hero = TestContentFactory.CreateCharacterDefinition("主角");
        var friend = TestContentFactory.CreateCharacterDefinition("故人");
        var other = TestContentFactory.CreateCharacterDefinition("旁人");
        var village = JsonSerializer.Deserialize<MapDefinition>("""
          {
            "id": "village", "name": "小村",
            "locations": [
              { "id": "hut_door", "name": "草屋门", "events": [{ "id": "enter", "action": "map('hut')" }] }
            ]
          }
          """, GameJson.Default)!;
        var hut = JsonSerializer.Deserialize<MapDefinition>("""
          {
            "id": "hut", "name": "草屋内",
            "locations": [
              { "id": "elder", "name": "长者", "events": [{ "id": "talk", "action": "story('elder_talk')" }] }
            ]
          }
          """, GameJson.Default)!;
        var quests = JsonSerializer.Deserialize<List<QuestDefinition>>("""
          [
            {
              "id": "tokens", "title": "三枚信物", "category": "side", "characterIds": ["故人"],
              "stages": [
                {
                  "id": "collect", "when": "story_completed('token_start')", "text": "寻回三枚信物",
                  "hints": [
                    { "text": "可往东海打听", "when": "story_completed('token_east')" },
                    { "text": "隐藏线索", "when": "story_completed('token_west')" }
                  ],
                  "objectives": [
                    { "text": "东海线索", "doneText": "已得东海信物", "done": "story_completed('token_east')" },
                    { "text": "西岳线索", "doneText": "已得西岳信物", "done": "story_completed('token_west')" },
                    { "text": "北山线索", "doneText": "已得北山信物", "done": "story_completed('token_north')" }
                  ]
                }
              ]
            },
            {
              "id": "rumor_case", "title": "酒楼传闻", "category": "rumor",
              "stages": [
                { "id": "hear", "when": "story_completed('rumor_heard')", "status": "rumor", "text": "听说有人招亲" }
              ]
            },
            {
              "id": "first_steps", "title": "初入江湖", "category": "main",
              "stages": [
                { "id": "visit", "when": "story_completed('born') && !story_completed('leave')", "text": "拜访长者",
                  "mapId": "hut", "locationId": "elder" },
                { "id": "travel", "when": "story_completed('leave')", "text": "出门闯荡",
                  "objectives": [
                    { "text": "准备行囊", "done": "false" },
                    { "text": "离开小村", "done": "story_completed('leave')" }
                  ] }
              ]
            },
            {
              "id": "shadow", "title": "暗记", "category": "side", "characterIds": ["故人"],
              "stages": [
                { "id": "secret", "when": "story_completed('leave')", "text": "暗中相助", "inJournal": false }
              ]
            }
          ]
          """, GameJson.Default)!;
        var script = StoryCompiler.Compile("""
            # token_start
            return
            # token_east
            return
            # token_west
            return
            # token_north
            return
            # rumor_heard
            return
            # born
            return
            # leave
            return
            # elder_talk
            return
            """);
        var repo = new JsonContentLoader().LoadFromPackage(
            new ContentPackage { Characters = [hero, friend, other], Maps = [village, hut], Quests = quests },
            new Dictionary<string, StoryScript> { ["test"] = script });
        var state = new GameState();
        state.Party.AddMember(TestContentFactory.CreateCharacterInstance("主角", hero));
        var s = new GameSession(state, repo, new DialogueHost());
        Assert.Empty(s.Quests.Entries);

        await s.StoryService.ExecuteAsync("token_start");
        await s.StoryService.ExecuteAsync("token_east");
        var entry = Assert.Single(s.Quests.Entries);
        Assert.Equal("1/3", entry.Progress);
        Assert.Contains("已得东海信物", entry.Objectives[0].Text);
        Assert.DoesNotContain("已得西岳信物", entry.Objectives[1].Text);
        Assert.Single(entry.Hints);
        Assert.Empty(s.Quests.Markers.Destinations(entry));
        var tokenNotes = s.State.Journal.ForQuest(entry.Id).ToArray();
        Assert.Single(tokenNotes);
        Assert.Same(tokenNotes[0], s.State.Journal.ForCharacter("故人").Last());
        Assert.Same(tokenNotes[0], s.State.Journal.Timeline.Last());
        Assert.Empty(s.State.Journal.ForCharacter("旁人"));

        await s.StoryService.ExecuteAsync("rumor_heard");
        Assert.Contains(s.Quests.Entries, x => x.Status == QuestStatus.Rumor);

        s.State.Story.MarkCompleted("born");
        s.Events.Publish(new StoryStateChangedEvent());
        var elder = hut.Locations.Single(x => x.Id == "elder");
        var door = village.Locations.Single(x => x.Id == "hut_door");
        var markers = s.Quests.Markers;
        Assert.Equal(MapMarkerKind.Active, markers.Resolve(hut.Id, elder, elder.Events.Single())?.Kind);
        s.Quests.Track("first_steps", true);
        Assert.Equal(MapMarkerKind.Tracked, markers.Resolve(hut.Id, elder, elder.Events.Single())?.Kind);
        Assert.Equal(MapMarkerKind.Tracked, markers.Resolve("village", door, door.Events.Single())?.Kind);
        Assert.Null(markers.Resolve("village", door, null));

        s.State.Story.MarkCompleted("leave");
        s.Events.Publish(new StoryStateChangedEvent());
        Assert.Null(markers.Resolve(hut.Id, elder, elder.Events.Single()));
        Assert.Contains(s.Quests.Entries, e => e.StageId == "travel" && e.Objectives[1].Current == 1);
        var privateStep = Assert.Single(s.State.Journal.ForQuest("shadow"));
        Assert.DoesNotContain(privateStep, s.State.Journal.Timeline);
        Assert.Contains(privateStep, s.State.Journal.ForCharacter("故人"));
    }

    [Fact]
    public void CountObjectivesTransitionThroughLocationTargetedStages()
    {
        var world = JsonSerializer.Deserialize<MapDefinition>("""
          {
            "id": "world", "name": "大地图", "kind": "large", "travelSpeed": 1, "defaultLocation": "messenger",
            "locations": [
              { "id": "messenger", "name": "信使", "position": { "x": 0, "y": 0 }, "events": [{ "id": "report", "action": "story('report')" }] },
              { "id": "sect_x", "name": "青门", "position": { "x": 10, "y": 0 }, "events": [{ "id": "visit", "action": "story('visit_x')" }] },
              { "id": "lake", "name": "南湖", "position": { "x": 20, "y": 0 }, "events": [{ "id": "final", "action": "story('final')" }] }
            ]
          }
          """, GameJson.Default)!;
        var quest = JsonSerializer.Deserialize<QuestDefinition>("""
          {
            "id": "alliance", "title": "诸派会盟", "category": "main",
            "stages": [
              { "id": "final", "when": "story_completed('sect_x_done')", "text": "前往南湖",
                "mapId": "world", "locationId": "lake" },
              { "id": "visit_x", "when": "story_completed('reported')", "text": "拜访青门",
                "mapId": "world", "locationId": "sect_x" },
              { "id": "report", "when": "story_completed('s1') && story_completed('s2') && story_completed('s3') && story_completed('s4') && story_completed('s5')",
                "text": "回报信使", "mapId": "world", "locationId": "messenger" },
              { "id": "gather", "when": "story_completed('start')", "text": "联络五派",
                "objectives": [
                  { "text": "已联络门派", "count": "(story_completed('s1')?1:0)+(story_completed('s2')?1:0)+(story_completed('s3')?1:0)+(story_completed('s4')?1:0)+(story_completed('s5')?1:0)", "target": 5 }
                ] }
            ]
          }
          """, GameJson.Default)!;
        var script = StoryCompiler.Compile("""
            # start
            return
            # s1
            return
            # s2
            return
            # s3
            return
            # s4
            return
            # s5
            return
            # reported
            return
            # sect_x_done
            return
            # report
            return
            # visit_x
            return
            # final
            return
            """);
        var repo = new JsonContentLoader().LoadFromPackage(
            new ContentPackage { Maps = [world], Quests = [quest] },
            new Dictionary<string, StoryScript> { ["test"] = script });
        var session = new GameSession(new GameState(), repo, new DialogueHost());
        QuestEntry Complete(string fact)
        {
            session.State.Story.MarkCompleted(fact);
            session.Events.Publish(new StoryStateChangedEvent());
            return session.Quests.Entries.Single(e => e.Id == "alliance");
        }

        Complete("start");
        foreach (var step in new[] { "s1", "s2", "s3" }) Complete(step);
        Assert.Equal("4/5", Complete("s4").Progress);
        Assert.Equal("messenger", Complete("s5").LocationId);
        Assert.Equal("sect_x", Complete("reported").LocationId);
        Assert.Equal("lake", Complete("sect_x_done").LocationId);
    }

    [Fact]
    public async Task NotesAndStagesPublishOnceAtCommitAndNeverOnAbandonOrReplacement()
    {
        var session = Create();
        var original = session.SaveGameService.CreateSave();
        var updates = 0;
        using var sub = session.Events.Subscribe<JournalChangedEvent>(_ => updates++);
        using (session.Execution.Begin("abandon"))
        {
            session.Narrative.Note("uncommitted", []);
            await session.StoryService.ExecuteAsync("hear");
            Assert.Empty(session.State.Journal.Entries);
            Assert.True(session.Quests.IsStage("lamp", "heard"));
            Assert.Empty(session.Quests.Entries);
        }
        Assert.Equal(0, updates);
        using (var stale = session.Execution.Begin("load"))
        {
            session.Narrative.Note("stale", []);
            session.SaveGameService.LoadSave(original);
            Assert.Equal(StoryOutcome.StateReplaced, stale.Complete());
        }
        using (var transaction = session.Execution.Begin("commit"))
        {
            session.Narrative.Note("heard at dawn", []);
            await session.StoryService.ExecuteAsync("hear");
            Assert.Equal(0, updates);
            transaction.Complete();
        }
        Assert.Equal(1, updates);
        Assert.Equal(["heard at dawn", "有人在等船"], session.State.Journal.Timeline.Select(e => e.Text));
        var save = JsonSerializer.Deserialize<SaveGame>(
            JsonSerializer.Serialize(session.SaveGameService.CreateSave(), GameJson.Default), GameJson.Default)!;
        session.SaveGameService.LoadSave(save);
        session.Quests.Select("lamp", "waiting");
        session.Quests.Select("lamp", null);
        Assert.Equal(["heard", "waiting"], session.State.Journal.ForQuest("lamp").Select(e => e.Link!.StageId));
        Assert.Equal(2, updates);
    }

    [Fact]
    public async Task SkippingToTheOutcomeDoesNotFabricateAPathAndAnObsoleteOverrideFallsBack()
    {
        var session = Create();
        await session.StoryService.ExecuteAsync("finish");
        var save = session.SaveGameService.CreateSave();
        var story = save.StoryState! with
        {
            Quests = new QuestBookRecord(new Dictionary<string, string> { ["lamp"] = "retired" }, ["lamp"])
        };
        session.SaveGameService.LoadSave(save with { StoryState = story });
        Assert.Equal("kept", Assert.Single(session.Quests.Entries).StageId);
        Assert.Equal("kept", Assert.Single(session.State.Journal.ForQuest("lamp")).Link!.StageId);
        Assert.Single(session.SaveGameService.CreateSave().StoryState!.Quests!.Tracked);
        session.Events.Publish(new StoryStateChangedEvent());
        Assert.Empty(session.SaveGameService.CreateSave().StoryState!.Quests!.Tracked);
    }

    [Fact]
    public async Task EveryCharacterInheritsHistoryWithoutAQuestOrNameLookup()
    {
        var hero = TestContentFactory.CreateCharacterDefinition("主角") with { Biography = "异乡人" };
        var peer = TestContentFactory.CreateCharacterDefinition("段誉");
        var repo = TestContentFactory.CreateRepository(characters: [hero, peer],
            storyScripts: [StoryCompiler.Compile("# note\njournal('同游大理', ['段誉'])")]);
        repo.Resources.Add("人物.段誉", new() { Id = "人物.段誉", Value = "大理公子" });
        var state = new GameState();
        var player = TestContentFactory.CreateCharacterInstance("主角", hero);
        player.Name = "段誉";
        state.Party.AddMember(player);
        var session = new GameSession(state, repo);
        session.PartyService.Follow("段誉");
        session.PartyService.Join("段誉");
        var friend = state.Party.GetMember("段誉");
        await session.StoryService.ExecuteAsync("note");
        session.PartyService.Leave("段誉");
        var history = state.Journal.ForCharacter("段誉").ToList();
        Assert.Equal([JournalKind.Companion, JournalKind.Note, JournalKind.Companion], history.Select(e => e.Link!.Kind));
        var intro = CharacterBiographyFormatter.FormatCn(player, repo, state.Journal);
        Assert.Contains("异乡人", intro);
        Assert.DoesNotContain("大理公子", intro);
        var biography = CharacterBiographyFormatter.FormatCn(friend, repo, state.Journal);
        Assert.Contains("大理公子", biography);
        Assert.Contains("同游大理", biography);
        Assert.Contains("分别", biography);
        Assert.Empty(state.Journal.ForCharacter("郭襄"));
    }

    [Fact]
    public void LegacyJournalIsReadableWithoutInventingQuestOrCompanionLinks()
    {
        var json = """{"Entries":[{"Timestamp":{"Year":1,"Month":1,"Day":1,"TimeSlot":"Chen"},"Text":"旧日"}]}""";
        var journal = JournalState.Restore(JsonSerializer.Deserialize<JournalRecord>(json, GameJson.Default));
        Assert.Equal("旧日", Assert.Single(journal.Timeline).Text);
        Assert.Empty(journal.ForCharacter("段誉"));
        Assert.Empty(journal.ForQuest("lamp"));
    }

    [Fact]
    public void MarkersFollowStaticPortalsAndOnlyUnfinishedVisibleEvents()
    {
        var maps = JsonSerializer.Deserialize<List<MapDefinition>>("""
          [
            {
              "id": "world", "name": "大地图", "kind": "large", "travelSpeed": 1, "defaultLocation": "sect",
              "locations": [
                { "id": "sect", "position": { "x": 0, "y": 0 }, "events": [{ "id": "enter_sect", "action": "map('sect')" }] },
                { "id": "city_a", "position": { "x": 10, "y": 0 }, "events": [{ "id": "battle_a", "action": "story('battle_a')" }] },
                { "id": "city_b", "position": { "x": 20, "y": 0 }, "events": [{ "id": "battle_b", "action": "story('battle_b')" }] }
              ]
            },
            {
              "id": "sect", "name": "宗门",
              "locations": [{ "id": "square", "events": [{ "id": "enter_square", "action": "map('square')" }] }]
            },
            {
              "id": "square", "name": "广场",
              "locations": [{ "id": "hall", "events": [{ "id": "enter_hall", "action": "map('hall')" }] }]
            },
            {
              "id": "hall", "name": "大殿",
              "locations": [
                {
                  "id": "master",
                  "events": [
                    { "id": "lesson", "action": "story('lesson')" },
                    { "id": "idle", "action": "story('idle')" }
                  ]
                }
              ]
            },
            {
              "id": "market", "name": "集市",
              "locations": [{ "id": "vendor", "events": [{ "id": "talk", "action": "story('vendor_talk')" }] }]
            }
          ]
          """, GameJson.Default)!;
        var quests = JsonSerializer.Deserialize<List<QuestDefinition>>("""
          [
            {
              "id": "sect_train", "title": "拜师学艺", "category": "side",
              "stages": [
                { "id": "done", "when": "story_completed('graduated')", "status": "completed", "text": "已出师" },
                { "id": "train", "when": "story_completed('joined')", "text": "前往大殿请教",
                  "mapId": "hall", "locationId": "master", "storyId": "lesson" }
              ]
            },
            {
              "id": "market_offer", "title": "集市邀约", "category": "side",
              "stages": [
                { "id": "offer", "when": "story_completed('offer_ready')", "status": "available",
                  "text": "集市问讯", "mapId": "market", "locationId": "vendor", "storyId": "vendor_talk" }
              ]
            },
            {
              "id": "defense", "title": "双城告急", "category": "main",
              "stages": [
                { "id": "cities", "when": "story_completed('alarm') && !(story_completed('win_a') && story_completed('win_b'))",
                  "text": "救援两城",
                  "objectives": [
                    { "id": "obj_a", "text": "驰援甲城", "done": "story_completed('win_a')", "journalText": "解了甲城之围", "mapId": "world", "locationId": "city_a" },
                    { "id": "obj_b", "text": "驰援乙城", "done": "story_completed('win_b')", "journalText": "解了乙城之围", "mapId": "world", "locationId": "city_b" }
                  ] },
                { "id": "report_back", "when": "story_completed('win_a') && story_completed('win_b')",
                  "status": "completed", "text": "两城解围" }
              ]
            }
          ]
          """, GameJson.Default)!;
        var script = StoryCompiler.Compile("""
            # joined
            return
            # graduated
            return
            # offer_ready
            return
            # alarm
            return
            # win_a
            return
            # win_b
            return
            # battle_a
            return
            # battle_b
            return
            # lesson
            return
            # idle
            return
            # vendor_talk
            return
            """);
        var repo = new JsonContentLoader().LoadFromPackage(
            new ContentPackage { Maps = maps, Quests = quests },
            new Dictionary<string, StoryScript> { ["test"] = script });
        var s = new GameSession(new GameState(), repo);
        void Complete(string story)
        {
            s.State.Story.MarkCompleted(story);
            s.Events.Publish(new StoryStateChangedEvent());
        }
        MapMarker? Mark(string map, string id, string action)
        {
            var place = repo.GetMap(map).Locations.Single(l => l.Id == id);
            var selected = place.Events.First(e => e.Action.Source.Contains(action, StringComparison.Ordinal));
            return s.Quests.Markers.Resolve(map, place, selected);
        }

        Assert.Null(Mark("hall", "master", "lesson"));
        Complete("joined");
        s.Quests.Track("sect_train", true);
        Assert.Equal(MapMarkerKind.Tracked, Mark("world", "sect", "map('sect')")?.Kind);
        Assert.Equal(MapMarkerKind.Tracked, Mark("sect", "square", "map('square')")?.Kind);
        Assert.Equal(MapMarkerKind.Tracked, Mark("square", "hall", "map('hall')")?.Kind);
        Assert.Equal(MapMarkerKind.Tracked, Mark("hall", "master", "lesson")?.Kind);
        Assert.Null(Mark("hall", "master", "idle"));
        Complete("graduated");
        Assert.Null(Mark("world", "sect", "map('sect')"));

        Assert.Null(Mark("market", "vendor", "vendor_talk"));
        Complete("offer_ready");
        Assert.Equal(MapMarkerKind.Available, Mark("market", "vendor", "vendor_talk")?.Kind);

        Complete("alarm");
        Assert.Equal(MapMarkerKind.Active, Mark("world", "city_a", "battle_a")?.Kind);
        Assert.Equal(MapMarkerKind.Active, Mark("world", "city_b", "battle_b")?.Kind);
        Complete("win_a");
        Assert.Null(Mark("world", "city_a", "battle_a"));
        Assert.Equal(MapMarkerKind.Active, Mark("world", "city_b", "battle_b")?.Kind);
        Complete("win_b");
        Assert.Null(Mark("world", "city_b", "battle_b"));
        Assert.Equal(["cities", "obj_a", "obj_b", "report_back"],
            s.State.Journal.ForQuest("defense").Select(e => e.Link!.ObjectiveId ?? e.Link.StageId));
    }

    [Fact]
    public async Task ReaderFollowsRumorIntoQuestAndPagesOnlyPublicHistory()
    {
        var s = Create();
        var reader = new JournalBrowser();
        await s.StoryService.ExecuteAsync("hear");
        reader.OpenDefault(s.Quests.Entries);
        Assert.Equal(QuestCategory.Rumor, reader.Page);
        await s.StoryService.ExecuteAsync("accept");
        reader.FollowSelection(s.Quests.Entries);
        Assert.Equal(QuestCategory.Side, reader.Page);
        var selected = reader.Selected(reader.Rows(s.Quests.Entries))!;
        Assert.Equal("waiting", selected.StageId);
        Assert.Contains(JournalBrowser.History(s.State.Journal, selected), e => e.Text == "有人在等船");
        await s.StoryService.ExecuteAsync("finish");
        reader.FollowSelection(s.Quests.Entries);
        Assert.True(reader.IsExpanded(QuestStatus.Completed));
        reader.OpenDefault(s.Quests.Entries);
        Assert.Null(reader.Page);
        var journal = new JournalState();
        for (var i = 0; i < 21; i++) journal.Append(s.State.Clock, i.ToString());
        journal.Append(new JournalEntry(s.State.Clock.ToRecord(), "private", new(JournalKind.Stage, [], InJournal: false)));
        var page = reader.Timeline(journal).ToList();
        Assert.Equal(20, page.Count);
        Assert.Equal("20", page.First().Text);
        reader.TurnPage(1);
        Assert.Equal("0", Assert.Single(reader.Timeline(journal)).Text);
        Assert.Empty(reader.Timeline(new JournalState()));
        Assert.Equal(0, reader.LogPage);
    }

    [Fact]
    public void AStoryTargetMustHaveADirectEntrance()
    {
        var json = QuestJson.Replace("\"target\":10", "\"target\":10, \"storyId\":\"chat\"");
        Assert.Contains("no matching map event", Assert.Throws<InvalidOperationException>(
            () => Load(json, "# chat\nreturn")).Message);
    }

    [Fact]
    public void OneMarkerWinsByTrackingThenAvailabilityRegardlessOfRepeatMode()
    {
        var map = JsonSerializer.Deserialize<MapDefinition>("""
          {"id":"town","name":"城里","locations":[{"id":"inn","events":[{"id":"idle","action":"story('chat')"}]}]}
          """, GameJson.Default)!;
        var quests = JsonSerializer.Deserialize<List<QuestDefinition>>("""
          [
            {"id":"a","title":"邀约","stages":[{"id":"start","when":"true","status":"available","text":"问问","mapId":"town","locationId":"inn"}]},
            {"id":"b","title":"赴约","stages":[{"id":"go","when":"true","text":"回去","mapId":"town","locationId":"inn"}]}
          ]
          """, GameJson.Default)!;
        var repo = new JsonContentLoader().LoadFromPackage(new ContentPackage { Maps = [map], Quests = quests },
            new Dictionary<string, StoryScript> { ["test"] = StoryCompiler.Compile("# chat\nreturn") });
        var s = new GameSession(new GameState(), repo);
        var place = map.Locations.Single();
        MapMarker? Resolve() => s.Quests.Markers.Resolve(map.Id, place, place.Events.Single());
        Assert.Equal(MapMarkerKind.Available, Resolve()?.Kind);
        s.Quests.Track("b", true);
        Assert.Equal(MapMarkerKind.Tracked, Resolve()?.Kind);
        Assert.Equal("赴约", Resolve()?.Title);
        Assert.Empty(s.State.Journal.Entries);
        s.Quests.Track("b", false);
        Assert.Equal(MapMarkerKind.Available, Resolve()?.Kind);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DiscoveryStopsAtWorldAndFollowsSelectedStory(bool inBook)
    {
        var maps = JsonSerializer.Deserialize<List<MapDefinition>>("""
          [
            {"id":"world","name":"大地图","kind":"large","travelSpeed":1,"defaultLocation":"sect","locations":[
              {"id":"sect","position":{"x":0,"y":0},"events":[{"id":"enter","action":"map('sect')"}]},
              {"id":"city","position":{"x":20,"y":0},"events":[{"id":"visit","action":"map('city')"}]}]},
            {"id":"city","name":"长安","locations":[{"id":"exit","events":[{"id":"leave","action":"map('world')"}]}]},
            {"id":"inn","name":"客栈","locations":[{"id":"exit","events":[{"id":"out","action":"map('city')"}]}]},
            {"id":"sect","name":"武当派","locations":[{"id":"hall","events":[{"id":"inside","action":"map('hall')"}]}]},
            {"id":"hall","name":"三清殿","locations":[{"id":"elder","events":[
              {"id":"meet","when":"story_completed('open') && !story_completed('closed')","action":"story('meet')"},
              {"id":"idle","action":"story('idle')"}]}]}
          ]
          """, GameJson.Default)!;
        var quest = JsonSerializer.Deserialize<QuestDefinition>("""
          {"id":"visit","title":"隐秘往事","stages":[
            {"id":"accepted","text":"归还信物","mapId":"hall","locationId":"elder"},
            {"id":"offer","status":"available","inBook":IN_BOOK,"storyId":"meet","text":"殿中有人",
             "when":"story_completed('ready') && !story_completed('expired')"}]}
          """.Replace("IN_BOOK", JsonSerializer.Serialize(inBook)), GameJson.Default)!;
        var script = StoryCompiler.Compile("# ready\nreturn\n# expired\nreturn\n# open\nreturn\n# closed\nreturn\n# meet\nreturn\n# idle\nreturn");
        var repo = new JsonContentLoader().LoadFromPackage(new ContentPackage { Maps = maps, Quests = [quest] },
            new Dictionary<string, StoryScript> { ["test"] = script });
        var s = new GameSession(new GameState(), repo);
        s.MapService.EnterMap("hall");
        MapMarker? Local()
        {
            var place = s.MapService.GetCurrentMap().Locations.Single();
            return s.Quests.Markers.Resolve(place.MapId, place.Location, place.Event);
        }
        MapMarkerKind? Portal(string map)
        {
            var place = repo.GetMap(map).Locations.First();
            return s.Quests.Markers.Resolve(map, place, place.Events.Single())?.Kind;
        }
        void Complete(string id)
        {
            s.State.Story.MarkCompleted(id);
            s.Events.Publish(new StoryStateChangedEvent());
        }

        var changes = new List<MapMarkerKind?>();
        using var subscription = s.Events.Subscribe<QuestBookChangedEvent>(_ => changes.Add(Portal("world")));
        Assert.Null(Portal("world"));
        Complete("ready");
        Assert.Equal(MapMarkerKind.Available, Assert.Single(changes));
        Assert.Equal(MapMarkerKind.Available, Portal("sect"));
        Assert.Null(Portal("city"));
        Assert.Null(Portal("inn"));
        Assert.Null(Local());
        Complete("open");
        Assert.Equal(MapMarkerKind.Available, Local()?.Kind);
        s.Quests.Track("visit", true);
        if (inBook)
        {
            Assert.Equal(MapMarkerKind.Tracked, Portal("inn"));
            Assert.Equal(MapMarkerKind.Tracked, Portal("city"));
            s.Quests.Track("visit", false);
            Assert.Null(Portal("city"));
        }
        else
        {
            Assert.Empty(s.Quests.Entries);
            Assert.Empty(s.State.Journal.Entries);
            Assert.Equal(new MapMarker(MapMarkerKind.Available, "", "殿中有人", ""), Local());
        }
        Complete("closed");
        Assert.Null(Local());
        Complete("expired");
        Assert.Null(changes.Last());
        Assert.Null(Portal("sect"));
        s.Quests.Select("visit", "accepted");
        Assert.False(Assert.Single(s.Quests.Entries).Tracked);
        Assert.Equal("归还信物", s.State.Journal.Timeline.Last().Text);
        Assert.Equal(MapMarkerKind.Active, Portal("world"));
        Assert.Null(Portal("sect"));
        Assert.Equal(MapMarkerKind.Active, Local()?.Kind);
    }

    private sealed class DialogueHost : IRuntimeHost
    {
        public ValueTask DialogueAsync(DialogueContext dialogue, CancellationToken token) => ValueTask.CompletedTask;
        public ValueTask<int> ChooseOptionAsync(ChoiceContext choice, CancellationToken token) =>
            throw new InvalidOperationException("Unexpected choice.");
        public ValueTask<BattleOutcome> ResolveBattleAsync(BattleContext battle, CancellationToken token) =>
            throw new InvalidOperationException("Unexpected battle.");
    }
}
