using System.Text.Json;
using System.Text.Json.Serialization;
using Game.Content.Loading;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Serialization;
using Game.Core.Story;
using Game.StoryDsl;

namespace Game.Tests;

public sealed class StandingPortraitTests
{
    private static JsonSerializerOptions ContentJson { get; } = new(GameJson.Default)
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    [Fact]
    public void StandingPortraitDefinition_DeserializesStringShorthand()
    {
        var definition = JsonSerializer.Deserialize<StandingPortraitDefinition>(
            "\"standing/heroine\"",
            ContentJson);

        Assert.NotNull(definition);
        var resolved = definition.Resolve();
        Assert.Equal("standing/heroine", resolved.Asset);
        Assert.Equal(StandingPortraitKind.Texture, resolved.Kind);
        Assert.True(resolved.Breathing);
        Assert.Equal(0d, resolved.OffsetX);
        Assert.Equal(0d, resolved.OffsetY);
        Assert.Equal(1d, resolved.Scale);
        Assert.False(resolved.FlipX);
        Assert.Null(resolved.Expression);
    }

    [Fact]
    public void StandingPortraitDefinition_DeserializesSpriteSheetAndTextureExpressionWithoutInheritingSheet()
    {
        const string json = """
            {
              "asset": "standing/wushi_sheet",
              "sheet": { "columns": 4, "rows": 1, "frameCount": 4, "fps": 6, "loop": true },
              "offset": [10, -5],
              "scale": 1.15,
              "flipX": true,
              "expressions": {
                "angry": "standing/wushi_angry",
                "smile": {
                  "asset": "res://assets/standing/wushi_smile.tscn",
                  "offset": [0, 0]
                }
              }
            }
            """;

        var definition = JsonSerializer.Deserialize<StandingPortraitDefinition>(json, ContentJson);
        Assert.NotNull(definition);

        var baseSpec = definition.Resolve();
        Assert.Equal(StandingPortraitKind.SpriteSheet, baseSpec.Kind);
        Assert.NotNull(baseSpec.Sheet);
        Assert.Equal(4, baseSpec.Sheet.EffectiveFrameCount);
        Assert.False(baseSpec.Breathing);
        Assert.Equal(10d, baseSpec.OffsetX);
        Assert.Equal(-5d, baseSpec.OffsetY);
        Assert.Equal(1.15d, baseSpec.Scale);
        Assert.True(baseSpec.FlipX);

        var angry = definition.Resolve("angry");
        Assert.Equal("standing/wushi_angry", angry.Asset);
        Assert.Equal(StandingPortraitKind.Texture, angry.Kind);
        Assert.Null(angry.Sheet);
        Assert.True(angry.Breathing);
        Assert.Equal(10d, angry.OffsetX);
        Assert.Equal(-5d, angry.OffsetY);
        Assert.Equal(1.15d, angry.Scale);
        Assert.True(angry.FlipX);
        Assert.Equal("angry", angry.Expression);

        var smile = definition.Resolve("SMILE");
        Assert.Equal("res://assets/standing/wushi_smile.tscn", smile.Asset);
        Assert.Equal(StandingPortraitKind.Scene, smile.Kind);
        Assert.Null(smile.Sheet);
        Assert.False(smile.Breathing);
        Assert.Equal(0d, smile.OffsetX);
        Assert.Equal(0d, smile.OffsetY);
        Assert.Equal("smile", smile.Expression);
    }

    [Fact]
    public void StandingPortraitDefinition_RejectsUnknownProperty()
    {
        const string json = """
            {
              "asset": "standing/hero",
              "unknownField": 123
            }
            """;

        Assert.Throws<JsonException>(() =>
            JsonSerializer.Deserialize<StandingPortraitDefinition>(json, ContentJson));
    }

    [Fact]
    public void JsonContentLoader_ValidatesStandingPortraitMetadata()
    {
        var validCharacter = new CharacterDefinition(
            Id: "武师",
            Name: "武师",
            Stats: new Dictionary<StatType, int>(),
            ExternalSkills: [],
            InternalSkills: [],
            TalentIds: [],
            EquipmentIds: [],
            StandingPortrait: new StandingPortraitDefinition(
                Asset: "standing/wushi_sheet",
                Sheet: new StandingPortraitSheetDefinition(Columns: 4, Rows: 1, FrameCount: 4, Fps: 6)));

        var validPackage = new ContentPackage
        {
            Characters = [validCharacter],
        };

        var loader = new JsonContentLoader();
        var repo = loader.LoadFromPackage(validPackage);
        Assert.NotNull(repo.GetCharacter("武师").StandingPortrait);

        var invalidScene = validCharacter with
        {
            StandingPortrait = new StandingPortraitDefinition(
                Asset: "standing/bad.png",
                Kind: StandingPortraitKind.Scene),
        };
        Assert.Throws<InvalidOperationException>(() =>
            loader.LoadFromPackage(new ContentPackage { Characters = [invalidScene] }));

        var invalidSheet = validCharacter with
        {
            StandingPortrait = new StandingPortraitDefinition(
                Asset: "standing/wushi_sheet",
                Sheet: new StandingPortraitSheetDefinition(Columns: 2, Rows: 2, FrameCount: 5, Fps: 6)),
        };
        Assert.Throws<InvalidOperationException>(() =>
            loader.LoadFromPackage(new ContentPackage { Characters = [invalidSheet] }));

        foreach (var invalid in new[]
        {
            new StandingPortraitDefinition("standing/hero", StandingPortraitKind.Texture,
                new StandingPortraitSheetDefinition(2, 2)),
            new StandingPortraitDefinition("standing/hero", Sheet: new StandingPortraitSheetDefinition(65536, 65536)),
        })
        {
            var character = validCharacter with { StandingPortrait = invalid };
            Assert.Throws<InvalidOperationException>(() =>
                loader.LoadFromPackage(new ContentPackage { Characters = [character] }));
        }

        var invalidScale = validCharacter with
        {
            StandingPortrait = new StandingPortraitDefinition(
                Asset: "standing/wushi",
                Scale: 0d),
        };
        Assert.Throws<InvalidOperationException>(() =>
            loader.LoadFromPackage(new ContentPackage { Characters = [invalidScale] }));

        var invalidOffset = validCharacter with
        {
            StandingPortrait = new StandingPortraitDefinition(
                Asset: "standing/wushi",
                Offset: [1d]),
        };
        Assert.Throws<InvalidOperationException>(() =>
            loader.LoadFromPackage(new ContentPackage { Characters = [invalidOffset] }));
    }

    [Fact]
    public void ConventionResolver_UsesPortraitStemBeforeCharacterIdAndExpressionBeforeBase()
    {
        var repository = TestContentFactory.CreateRepository(resources:
        [
            new ResourceDefinition { Id = "头像.士兵", Value = "head/shibing" },
        ]);

        var keys = StandingPortraitConventionResolver.GetCandidateKeys("武师", "头像.士兵", repository);
        Assert.Equal(["shibing", "武师"], keys);

        var entries = StandingPortraitConventionResolver.GetCandidateLookupEntries(keys, "angry");
        Assert.Collection(entries,
            e => Assert.Equal(("res://assets/standing/shibing_angry.tscn", StandingPortraitKind.Scene, "angry"), (e.Reference, e.Kind, e.Expression)),
            e => Assert.Equal(("standing/shibing_angry", StandingPortraitKind.Texture, "angry"), (e.Reference, e.Kind, e.Expression)),
            e => Assert.Equal(("res://assets/standing/武师_angry.tscn", StandingPortraitKind.Scene, "angry"), (e.Reference, e.Kind, e.Expression)),
            e => Assert.Equal(("standing/武师_angry", StandingPortraitKind.Texture, "angry"), (e.Reference, e.Kind, e.Expression)),
            e => Assert.Equal(("res://assets/standing/shibing.tscn", StandingPortraitKind.Scene, "angry"), (e.Reference, e.Kind, e.Expression)),
            e => Assert.Equal(("standing/shibing", StandingPortraitKind.Texture, null), (e.Reference, e.Kind, e.Expression)),
            e => Assert.Equal(("res://assets/standing/武师.tscn", StandingPortraitKind.Scene, "angry"), (e.Reference, e.Kind, e.Expression)),
            e => Assert.Equal(("standing/武师", StandingPortraitKind.Texture, null), (e.Reference, e.Kind, e.Expression)));
    }

    [Fact]
    public void SceneReceivesAnimationNameWithoutAnExplicitVariant()
    {
        var scene = new StandingPortraitDefinition("standing/hero.tscn");
        Assert.Equal("smile", scene.Resolve(" smile ").Expression);
        Assert.Null(new StandingPortraitDefinition("standing/hero").Resolve("smile").Expression);
    }

    [Fact]
    public void VariantsRespectExplicitBreathingUnlessOverridden()
    {
        var portrait = new StandingPortraitDefinition("standing/hero", Breathing: false,
            Expressions: new Dictionary<string, StandingPortraitVariantDefinition>
            {
                ["calm"] = new("standing/calm"),
                ["angry"] = new("standing/angry", Breathing: true),
            });
        Assert.False(portrait.Resolve("calm").Breathing);
        Assert.True(portrait.Resolve("angry").Breathing);
    }

    [Fact]
    public void StoryCompiler_ParsesExpressionTagOnDialogueAndRejectsOnChoiceOrDuplicate()
    {
        var script = StoryCompiler.Compile("""
            # 测试
            黄蓉：[#voice=hr.01][#expr=smile]靖哥哥！
            """);

        var dialogue = Assert.IsType<DialogueStep>(Assert.Single(script.Segments[0].Steps));
        Assert.Equal("黄蓉", dialogue.Speaker);
        Assert.Equal("hr.01", dialogue.VoiceId);
        Assert.Equal("smile", dialogue.Expression);
        Assert.Equal("靖哥哥！", dialogue.Text);

        Assert.Throws<StoryCompilationException>(() =>
            StoryCompiler.Compile("""
                # 选择
                黄蓉：[#expr=smile]选哪一个？
                - 甲
                - 乙
                """));

        Assert.Throws<StoryCompilationException>(() =>
            StoryCompiler.Compile("""
                # 重复
                黄蓉：[#expr=smile][#expr=angry]你好
                """));
    }

    [Theory]
    [InlineData("background('地图.竹林')", StorySceneKind.Background, "地图.竹林")]
    [InlineData("map('大地图', '南贤居')", StorySceneKind.Map, "大地图")]
    [InlineData("set_map('客栈')", StorySceneKind.Map, "客栈")]
    [InlineData("tutorial('村庄')", StorySceneKind.Map, "村庄")]
    [InlineData("battle test", StorySceneKind.Battle, "test")]
    [InlineData("background(unknown_variable)", null, null)]
    [InlineData("music('地图.竹林')", null, null)]
    [InlineData("x = 1\nbackground('地图.竹林')", null, null)]
    public async Task SceneHintOnlyUsesImmediateLiteralTargets(string command, StorySceneKind? kind, string? id)
    {
        var script = StoryCompiler.Compile("# start\n主角：出发\n" + command);
        var host = new CaptureDialogueHost();
        await foreach (var item in new StoryRuntime().RunAsync(script, host))
        {
            if (item is not DialogueReadyEvent ready) continue;
            Assert.Equal(kind is null ? null : new StorySceneHint(kind.Value, id!), ready.Dialogue.NextScene);
            Assert.Null(ready.Dialogue.NextPortrait);
            return;
        }
        Assert.Fail("Expected a dialogue before the command.");
    }

    [Fact]
    public async Task PortraitHint_OnlyLooksAheadToAdjacentDialogue()
    {
        var script = StoryCompiler.Compile("""
            # 测试
            甲：一
            乙：[#expr=smile]二
            x = 1
            丙：三
            """);
        var host = new CaptureDialogueHost();
        await foreach (var _ in new StoryRuntime().RunAsync(script, host)) { }

        Assert.Equal(3, host.Dialogues.Count);
        Assert.Equal(new DialoguePortraitHint("乙", "smile"), host.Dialogues[0].NextPortrait);
        Assert.Null(host.Dialogues[1].NextPortrait);
        Assert.Null(host.Dialogues[2].NextPortrait);
    }

    [Fact]
    public async Task StoryRuntime_PropagatesExpressionIntoDialogueContext()
    {
        var script = StoryCompiler.Compile("""
            # 测试
            武师：[#expr=angry]看招！
            """);
        var host = new CaptureDialogueHost();
        var runtime = new StoryRuntime();

        await foreach (var _ in runtime.RunAsync(script, host))
        {
        }

        Assert.Single(host.Dialogues);
        Assert.Equal("武师", host.Dialogues[0].Speaker);
        Assert.Equal("angry", host.Dialogues[0].Expression);
        Assert.Equal("看招！", host.Dialogues[0].Text);
    }

    private sealed class CaptureDialogueHost : IStoryRuntimeContext
    {
        public List<DialogueContext> Dialogues { get; } = [];
        public bool IsExecutionActive => true;
        public ExpressionEnvironment ExpressionEnvironment { get; } = new(
            new DictionaryExpressionVariableResolver(new Dictionary<string, ExpressionValue>()),
            new ExpressionFunctionRegistryBuilder().Build());

        public ValueTask DialogueAsync(DialogueContext dialogue, CancellationToken cancellationToken)
        {
            Dialogues.Add(dialogue);
            return ValueTask.CompletedTask;
        }

        public ValueTask<int> ChooseOptionAsync(ChoiceContext choice, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<BattleOutcome> ResolveBattleAsync(BattleContext battle, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask PlayEffectAsync(string effectId, CancellationToken cancellationToken) =>
            ValueTask.CompletedTask;

        public ValueTask<StoryCommandResult> ExecuteCommandAsync(
            string name,
            IReadOnlyList<ExpressionValue> args,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult(StoryCommandResult.None);

        public ValueTask AssignVariableAsync(string name, ExpressionValue value, CancellationToken cancellationToken) =>
            ValueTask.CompletedTask;

        public ValueTask<bool> DeleteVariableAsync(string name, CancellationToken cancellationToken) =>
            ValueTask.FromResult(false);

        public ValueTask GameOverAsync(CancellationToken cancellationToken) =>
            ValueTask.CompletedTask;
    }
}
