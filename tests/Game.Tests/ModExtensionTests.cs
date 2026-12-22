using System.Text.Json;
using Game.Application;
using Game.Core.Abstractions;
using Game.Content.Loading;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Persistence;
using Game.Core.Serialization;
using Game.Core.Story;
using Game.StoryDsl;

namespace Game.Tests;

public sealed partial class ModExtensionTests
{
    private sealed class Host : IRuntimeHost
    {
        public ValueTask DialogueAsync(DialogueContext dialogue, CancellationToken token) => ValueTask.CompletedTask;
        public ValueTask<int> ChooseOptionAsync(ChoiceContext choice, CancellationToken token) => throw new InvalidOperationException();
        public ValueTask<BattleOutcome> ResolveBattleAsync(BattleContext battle, CancellationToken token) =>
            ValueTask.FromResult(BattleOutcome.Win);
    }

    private static SaveGame RoundTrip(GameSession session) =>
        JsonSerializer.Deserialize<SaveGame>(JsonSerializer.Serialize(session.SaveGameService.CreateSave(), GameJson.Default),
            GameJson.Default)!;

    [Fact]
    public void TutorialWorksUsingTheJsonPrintedInTheGuide()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "engine-free-rpg.slnx"))) root = root.Parent;
        var guide = File.ReadAllText(Path.Combine(root!.FullName, "docs", "mod-extensions.md")).ReplaceLineEndings("\n");
        var snippets = guide.Split("```json\n").Skip(1).Select(x => x.Split("```")[0]).ToArray();
        var package = new ContentPackage
        {
            Fields = [Json<FieldDefinition>(snippets[1])],
            Rules = [Json<RuleDefinition>(snippets[3])],
            Actions = [Json<ModActionDefinition>(snippets[4])],
            Views = [Json<ModViewDefinition>(snippets[5])],
            Subscriptions = [Json<SubscriptionDefinition>(snippets[6])]
        };
        var session = Session(package);
        var ext = session.Extensions;
        int Practice() => ext.Read("clinic.practice", "run").AsInt32("clinic");
        Assert.True(ext.Press("clinic.summary", "run"));
        Assert.True(ext.Press("clinic.summary", "run"));
        var save = RoundTrip(session);
        Assert.True(ext.Press("clinic.summary", "run"));
        Assert.Equal(15, Practice());
        session.SaveGameService.LoadSave(save);
        Assert.Equal(10, Practice());
        for (var i = 0; i < 4; i++) Assert.True(ext.Press("clinic.summary", "run"));
        Assert.False(ext.Press("clinic.summary", "run"));
        session.Extensions.BattleEnded("test", true);
        ext.Run("clinic.study");
        Assert.Equal(31, Practice());
        Assert.Equal("clinic.after_battle", ext.History.Last().Source);
    }

    private static T Json<T>(string source) => JsonSerializer.Deserialize<T>(source, GameJson.Default)!;
    private static ContentPackage Sample() => new()
    {
        Fields = [Json<FieldDefinition>("""{"id":"a.x","target":"run","type":"number","default":2,"max":5}""")],
        Actions = [Json<ModActionDefinition>("""
            {"id":"a.fail","steps":[{"call":"field_add('a.x', 'run', 1)"},{"call":"field_add('a.x', 'run', 5)"}]}
            """)]
    };

    private static GameSession Session(ContentPackage p) => new(new GameState(), new JsonContentLoader().LoadFromPackage(p));

    [Fact]
    public void DraftAndCheckpointRollbackAreIndependentAndDoNotPublishTransientChanges()
    {
        var s = Session(Sample());
        var ext = s.Extensions;
        Assert.Throws<InvalidOperationException>(() => ext.Run("a.fail"));
        Assert.Equal("2", ext.Read("a.x", "run").ToString());
        using (s.Execution.Begin("abort"))
        {
            ext.Add("a.x", "run", 1);
            Assert.Equal("3", ext.Read("a.x", "run").ToString());
            Assert.Empty(ext.History);
        }
        Assert.Equal("2", ext.Read("a.x", "run").ToString());
        using (var turn = s.Execution.Begin("commit"))
        {
            ext.Add("a.x", "run", 1);
            ext.Add("a.x", "run", 2);
            turn.Complete();
        }
        var change = Assert.Single(ext.History);
        Assert.Equal("2", change.Before.ToString());
        Assert.Equal("5", change.After.ToString());
        var snapshot = RoundTrip(s);
        using (var stale = s.Execution.Begin("stale"))
        {
            ext.ResetField("a.x", "run");
            s.SaveGameService.LoadSave(snapshot);
            Assert.Equal(StoryOutcome.StateReplaced, stale.Complete());
        }
        Assert.Empty(ext.History);
        Assert.Equal("5", ext.Read("a.x", "run").ToString());
    }

    [Fact]
    public void ExplicitDefaultSurvivesDisabledPackageAndInvalidMigrationDoesNotReplaceState()
    {
        var s = Session(Sample());
        var old = RoundTrip(s);
        s.Extensions.Set("a.x", "run", ExpressionValue.FromNumber(2));
        var dormant = Session(new());
        dormant.SaveGameService.LoadSave(RoundTrip(s));
        var package = Sample();
        package.Fields[0] = package.Fields[0] with { Default = Json("3") };
        var updated = Session(package);
        updated.SaveGameService.LoadSave(RoundTrip(dormant));
        Assert.Equal("2", updated.Extensions.Read("a.x", "run").ToString());
        updated.Extensions.ResetField("a.x", "run");
        Assert.Equal("3", updated.Extensions.Read("a.x", "run").ToString());
        updated.SaveGameService.LoadSave(old);
        Assert.Equal("3", updated.Extensions.Read("a.x", "run").ToString());
        package.Fields[0] = package.Fields[0] with { Min = 3 };
        var incompatible = Session(package);
        var original = incompatible.State;
        Assert.Throws<InvalidOperationException>(() => incompatible.SaveGameService.LoadSave(RoundTrip(dormant)));
        Assert.Same(original, incompatible.State);

        static JsonElement Json(string number) => JsonDocument.Parse(number).RootElement.Clone();
    }

    [Theory]
    [InlineData("field_add('a.x', 'no', 1)")]
    [InlineData("field_set('a.x', 'run', false)")]
    [InlineData("field_reset('a.unknown', 'run')")]
    [InlineData("field_add(variable, 'run', 1)")]
    [InlineData("if field_bool('a.x', 'run')\n  return")]
    [InlineData("run_action('a.fail', 1)")]
    public void InvalidCallsRejectedBeforePlay(string command)
    {
        Assert.Throws<ContentLoadException>(() => new JsonContentLoader().LoadFromPackage(Sample(),
            new Dictionary<string, StoryScript> { ["test"] = StoryCompiler.Compile("# test\n" + command) }));
    }

    [Fact]
    public void RecheckVisibleLocationsOnlyAndNeverRerollChance()
    {
        var package = Sample();
        package.Maps.Add(Json<MapDefinition>("""
        { "id":"hub", "name":"村", "locations":[
          {"id":"roll","events":[{"id":"r","when":"chance(0.5)","action":"field_reset('a.x','run')"}]},
          {"id":"gate","events":[{"id":"g","when":"field_number('a.x','run') >= 4","action":"field_reset('a.x','run')"}]}
        ]}
        """));
        var rng = new CountingRandom();
        var s = new GameSession(new GameState(), new JsonContentLoader().LoadFromPackage(package), randomService: rng);
        var initial = s.MapService.EnterMap("hub");
        Assert.Equal("roll", Assert.Single(initial.Locations).Location.Id);
        s.Extensions.Add("a.x", "run", 2);
        var updated = s.MapService.RefreshFieldLocations(initial);
        Assert.Equal(2, updated.Locations.Count);
        Assert.Same(initial.Locations[0].Event, updated.Locations[0].Event);
        Assert.Same(updated, s.MapService.RefreshFieldLocations(updated));
        Assert.Throws<InvalidOperationException>(() => s.Extensions.Explain("chance(0.5)"));
        var explanation = s.Extensions.Explain("morality > 60 and unknown > 1");
        Assert.Contains("morality = 50", explanation);
        Assert.Contains("morality > 60 = false", explanation);
        Assert.DoesNotContain("unknown =", explanation);
        Assert.Equal(1, rng.Draws);
    }

    private sealed class CountingRandom : IRandomService
    {
        public int Draws { get; private set; }
        public double NextDouble() { Draws++; return 0; }
        public int Next(int minInclusive, int maxExclusive) => minInclusive;
    }

    [Fact]
    public async Task StoryBattleFeedsEventBeforeNextBranch()
    {
        var package = Sample();
        package.Battles.Add(new BattleDefinition { Id = "arena", Name = "arena", Background = "battle_bg/test" });
        package.Subscriptions.Add(Json<SubscriptionDefinition>("""
        { "id":"a.won", "event":"battle_ended",
          "handler":{"when":"event_id == 'arena' and event_result == 'win'","call":"field_add('a.x','run',event_value)"} }
        """));
        var scripts = new Dictionary<string, StoryScript>
        {
            ["test"] = StoryCompiler.Compile("""
            # arena_win
            battle arena
            - win
              if field_number('a.x','run') == 3
                field_add('a.x','run',1)
            """)
        };
        var s = new GameSession(new GameState(), new JsonContentLoader().LoadFromPackage(package, scripts), new Host());
        await s.StoryService.ExecuteAsync("arena_win");
        Assert.Equal("4", Assert.Single(s.Extensions.History).After.ToString());
    }

    [Fact]
    public void AuthorCollectionSupportsCustomRowsAndTypedValues()
    {
        var p = Sample();
        p.Collections.Add(new("a.shops", [new("north","北市"), new("south","南市")]));
        p.Fields.Add(Json<FieldDefinition>("""{"id":"a.credit","target":"a.shops","type":"number","default":0}"""));
        p.Views.Add(Json<ModViewDefinition>("""
        {"id":"a.top","title":"口碑","template":"list","source":"a.shops","slot":"hero.adventure",
         "columns":[{"label":"商铺","value":"row_name"}],"sortBy":"field_number('a.credit',row_id)","limit":1}
        """));
        var s = Session(p);
        s.Extensions.Add("a.credit","south",2);
        Assert.Equal("南市", Assert.Single(Assert.Single(s.Extensions.Views()).Rows).Cells[0]);
        Assert.Throws<InvalidOperationException>(() => s.Extensions.Add("a.credit","unknown",1));
    }

    [Fact]
    public void CyclesRandomnessAndUnknownSymbolsRejected()
    {
        var p = Sample();
        p.Rules.Add(Json<RuleDefinition>("""{"id":"a.r","type":"bool","value":"rule_bool('a.r')"}"""));
        Assert.ThrowsAny<InvalidOperationException>(() => Session(p));
        p.Rules[0] = Json<RuleDefinition>("""{"id":"a.r","type":"bool","value":"chance(0.5)"}""");
        Assert.ThrowsAny<InvalidOperationException>(() => Session(p));
        p.Rules[0] = Json<RuleDefinition>("""{"id":"a.r","type":"bool","value":"misspelled()"}""");
        Assert.ThrowsAny<InvalidOperationException>(() => Session(p));
    }
}
