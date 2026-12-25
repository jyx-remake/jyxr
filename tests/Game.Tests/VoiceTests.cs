using Game.Content.Loading;
using Game.Core.Battle;
using Game.Core.Model;
using Game.Core.Model.Skills;
using Game.Presentation.Battle;

namespace Game.Tests;

public sealed class VoiceTests
{
    private static BattleUnit Actor(string id = "u") => new(id,
        TestContentFactory.CreateCharacterInstance("instance",
            TestContentFactory.CreateCharacterDefinition("乔峰", gender: CharacterGender.Male,
                stats: new Dictionary<StatType, int> { [StatType.MaxHp] = 100 })), 1, new GridPosition(0, 0));

    private static readonly BattleSkillCastInfo Cast = new("base", "resolved", "招式", SkillKind.Form,
        false, null, null, null);

    [Fact]
    public void MissingTakesFallThroughWithoutConsumingCooldownAndLegendUsesOneVoice()
    {
        var config = new GameConfig { LegendMaleVoiceSfxIds = ["legacy"] };
        config.Voices.Profiles["乔峰"] = new() { ["skill:resolved"] = ["missing"], ["skill:base"] = ["base"] };
        config.Voices.Profiles["@male"] = new() { ["skill:resolved"] = ["shared"] };
        var played = new List<string>();
        var director = new BattleVoiceDirector(config, (clip, priority) =>
        {
            Assert.Equal(BattleVoicePriority.Legend, priority);
            if (clip == "missing") return false;
            played.Add(clip);
            return true;
        }, () => 0, new Random(0));
        var actor = Actor();
        var legend = Cast with { IsLegend = true };
        director.Cast(actor, legend, []);
        config.Voices.Profiles.Remove("@male");
        director.Cast(actor, legend, []);
        config.Voices.Profiles.Clear();
        director.Cast(actor, legend, []);
        Assert.Equal(["shared", "base", "legacy"], played);
    }

    [Fact]
    public void CooldownsUseElapsedTimeAndOnlySuccessfulPlaybackCounts()
    {
        var config = new GameConfig();
        config.Voices.Profiles["乔峰"] = new() { ["skill:resolved"] = ["a", "b"], ["speech:看招"] = ["line"] };
        var now = 0L;
        var enabled = false;
        var played = new List<string>();
        var director = new BattleVoiceDirector(config, (clip, _) =>
        {
            if (!enabled) return false;
            played.Add(clip);
            return true;
        }, () => now, new Random(1));
        var actor = Actor();
        director.Cast(actor, Cast, []);
        enabled = true;
        director.Cast(actor, Cast, []);
        director.Speech(Actor("other"), "看招");
        now = 3000;
        director.Cast(actor, Cast, []);
        Assert.Single(played);
        now = 8000;
        director.Cast(actor, Cast, []);
        Assert.Equal(2, played.Count);
        Assert.NotEqual(played[0], played[1]);
        now += 3000;
        director.Speech(actor, "看招");
        Assert.Equal("line", played[2]);
    }

    [Fact]
    public void UnvoicedSupportActionsAndScriptedSpeechDoNotGetGenericAttackShouts()
    {
        var config = new GameConfig { BattleVoice = new() { AttackChance = 1 } };
        config.Voices.Profiles["乔峰"] = new() { ["attack"] = ["ha"], ["speech:看招"] = ["line"] };
        var played = new List<string>();
        var director = new BattleVoiceDirector(config, (clip, _) =>
        {
            played.Add(clip);
            return true;
        }, () => 0, new Random(1));
        var actor = Actor();
        var hit = new BattleFact(BattleFactKind.Damaged, "enemy", damage: new BattleDamageEvent(5, false, actor.Id));
        var speech = new BattleCue(BattleCueKind.SpeechRequested, actor.Id, speech: new BattleSpeechCue("看招"));
        director.Cast(actor, Cast, []);
        director.Cast(actor, Cast, [hit, speech]);
        Assert.Empty(played);
        director.Cast(actor, Cast, [hit]);
        Assert.Equal(["ha"], played);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OnlyPlayableSpeechSuppressesTheAttackShout(bool sharedVoiceExists)
    {
        var config = new GameConfig { BattleVoice = new() { AttackChance = 1 } };
        config.Voices.Profiles["乔峰"] = new() { ["attack"] = ["ha"], ["speech:看招"] = ["absent"] };
        config.Voices.Profiles["@male"] = new() { ["speech:看招"] = ["shared"] };
        var played = new List<string>();
        var director = new BattleVoiceDirector(config, (clip, _) => { played.Add(clip); return true; },
            () => 0, new AlwaysRoll(), clip => sharedVoiceExists && clip == "shared");
        var actor = Actor();
        director.Cast(actor, Cast, [
            new BattleFact(BattleFactKind.Damaged, "enemy", damage: new BattleDamageEvent(5, false, actor.Id)),
            new BattleCue(BattleCueKind.SpeechRequested, actor.Id, speech: new BattleSpeechCue("看招"))
        ]);
        if (sharedVoiceExists) Assert.Empty(played);
        else Assert.Equal(["ha"], played);
    }

    [Fact]
    public void CrowdReactionsAreThrottledAndDefeatCanPreempt()
    {
        var config = new GameConfig();
        config.Voices.Profiles["@male"] = new() { ["hurt"] = ["hurt"], ["defeat"] = ["down"] };
        var played = new List<BattleVoicePriority>();
        var director = new BattleVoiceDirector(config, (_, priority) =>
        {
            played.Add(priority);
            return true;
        }, () => 0, new AlwaysRoll());
        director.React(Actor(), false);
        director.React(Actor("second"), false);
        director.React(Actor(), true);
        Assert.Equal([BattleVoicePriority.Hurt, BattleVoicePriority.Defeat], played);
    }

    private sealed class AlwaysRoll : Random
    {
        public override double NextDouble() => 0;
    }

    [Fact]
    public void VoicePacksMergeByCueAndValidateAfterComposition()
    {
        var dir = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "TestScratch", Guid.NewGuid().ToString("N")));
        try
        {
            ModContentInput Pack(string name, string json)
            {
                var input = new ModContentInput(name, Path.Combine(dir.FullName, name), name == "base");
                Directory.CreateDirectory(input.DataDirectoryPath);
                File.WriteAllText(Path.Combine(input.DataDirectoryPath, "voices.json"), json);
                return input;
            }
            var primary = Pack("base", """
                {"speakers":{"hero":"shared"},"dialogue":{"one":"a"},"profiles":{"shared":{"attack":["a"],"hurt":["h"]}}}
                """);
            var addon = Pack("addon", """
                {"dialogue":{"one":"b"},"profiles":{"shared":{"attack":["b","b"]}}}
                """);
            var catalog = new VoiceCatalog();
            VoiceCatalogLoader.Load(catalog, [primary, addon]);
            Assert.Equal("b", catalog.Dialogue["one"]);
            Assert.Equal(["b"], catalog.Clips("hero", CharacterGender.Neutral, "attack").Single());
            Assert.Equal(["h"], catalog.Clips("hero", CharacterGender.Neutral, "hurt").Single());
            foreach (var invalid in new[]
            {
                """{"speakers":{"a":"unknown"}}""",
                """{"profiles":{"a":{"hurt":[]}}}""",
                """{"profiles":{"a":{"typo":["x"]}}}""",
                """{"dialogue":{"bad":""}}"""
            })
                Assert.Throws<ContentLoadException>(() => VoiceCatalogLoader.Load(new(), [Pack("bad", invalid)]));
        }
        finally
        {
            dir.Delete(true);
        }
    }
}
