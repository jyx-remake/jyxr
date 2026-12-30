using System.Reflection;
using System.Text.Json;
using Game.Application;
using Game.Application.Mods;
using Game.Content.Loading;
using Game.Core.Abstractions;
using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Model.Skills;
using Game.Presentation.Battle;

namespace Game.Tests;

public sealed class ModRuntimePluginTests
{
    [Fact]
    public void ManifestPreflightReportsConflictsBeforeLoadingAnyAssembly()
    {
        var root = ProjectDataRoot.FromPath(Path.GetTempPath());
        ModContext Create(string id, ModType type) => new(root, root.Path,
            new ModManifest(id, id, "1", type, SaveImpact.Structural, Dependencies: [],
                Assemblies: ["missing.dll"], Capabilities: ["battle.ai"], ApiVersion: ModModuleApi.CurrentVersion));
        var main = Create("base", ModType.Game);
        var addon = Create("addon", ModType.Addon);
        var exclusive = addon with { Manifest = addon.Manifest with { ExclusiveCapabilities = ["battle.ai"] } };
        var error = Assert.Throws<InvalidOperationException>(() => ModPluginPreflight.Validate(new(main, [exclusive])));
        Assert.Contains("battle.ai", error.Message);
        Assert.Contains("addon", error.Message);
        Assert.Throws<FileNotFoundException>(() => ModPluginPreflight.Validate(new(main, [addon])));
        ModPluginPreflight.Validate(new(main, [exclusive]), false);
        Assert.Throws<InvalidOperationException>(() => ModPluginPreflight.Validate(
            new(main, [addon with { Manifest = addon.Manifest with { RequiresCode = true } }]), false));
        Assert.Throws<InvalidOperationException>(() => ModPluginPreflight.Validate(
            new(main, [addon with { Manifest = addon.Manifest with { ApiVersion = 99 } }])));
        Assert.Throws<InvalidOperationException>(() => (addon.Manifest with { Assemblies = [] }).Validate());
        Assert.Throws<InvalidOperationException>(() => (addon.Manifest with { ExclusiveCapabilities = ["undeclared"] }).Validate());
    }

    [Fact]
    public void DefaultRegistryProvidesBuiltInBattleAgentFactory()
    {
        var registry = ModRuntimeRegistry.CreateDefault();
        var factory = registry.GetRequired<IBattleAgentFactory>();
        Assert.IsType<DefaultBattleAgentFactory>(factory);
        Assert.Contains(registry.GetRegistrations(), r =>
            r.ServiceType == typeof(IBattleAgentFactory) && r.OwnerModId == "engine");

        var session = new GameSession(new GameState(), TestContentFactory.CreateRepository());
        Assert.IsType<DefaultBattleAgentFactory>(session.RuntimeServices.GetRequired<IBattleAgentFactory>());
    }

    [Fact]
    public void RegistryDecoratesAndDisposesInReverseOrder()
    {
        var registry = ModRuntimeRegistry.CreateDefault();
        var order = new List<string>();
        registry.RegisterDisposable(new CallbackDisposable(() => order.Add("first")));
        registry.RegisterDisposable(new CallbackDisposable(() => order.Add("second")));
        registry.Decorate<IBattleAgentFactory>(inner => new WrappingFactory(inner), "custom.ai");

        var registration = Assert.Single(registry.GetRegistrations(), r => r.ServiceType == typeof(IBattleAgentFactory));
        Assert.Equal("custom.ai", registration.OwnerModId);
        Assert.IsType<WrappingFactory>(registry.GetRequired<IBattleAgentFactory>());

        registry.DisposeOwnedResources();
        Assert.Equal(["second", "first"], order);

        var empty = new ModRuntimeRegistry();
        Assert.Throws<InvalidOperationException>(() => empty.GetRequired<IBattleAgentFactory>());
        Assert.Throws<InvalidOperationException>(() => empty.Decorate<IBattleAgentFactory>(f => f, "other"));
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(-1, false)]
    [InlineData(double.NaN, false)]
    [InlineData(double.PositiveInfinity, false)]
    [InlineData(1e30, false)]
    public void OnlyFiniteBoundedPresentationPlansAreAccepted(double delay, bool accepted)
    {
        var skill = new BattleSkillPresentationPlan(delay, delay, delay, false, null, null, null);
        Assert.Equal(accepted, BattleTiming.Valid(skill));
        Assert.Equal(accepted, BattleTiming.Valid(new BattleMovePresentationPlan(false, delay)));
        Assert.False(BattleTiming.Valid((BattleSkillPresentationPlan?)null));
        Assert.False(BattleTiming.Valid(skill with { SkillNameDelaySeconds = 1, SkillImpactDelaySeconds = 0 }));
    }

    [Fact]
    public void DefaultBattlePresentationDirectorUsesBuiltInTimingsAndLegendOverlayRule()
    {
        var repo = TestContentFactory.CreateRepository();
        var (state, _, hero, _) = CreateMinimalBattle(repo);
        var battle = new BattleDefinition { Id = "test.battle", Name = "Test", Background = "bg" };
        var skillDef = TestContentFactory.CreateExternalSkill("s1", animation: "anim.slash", audio: "sfx.slash");
        var skill = new ExternalSkillInstance(skillDef, hero.Character, active: true);

        using var director = new DefaultBattlePresentationDirectorFactory().Create(
            new BattlePresentationDirectorCreationContext(battle, state, repo, new GameConfig()));

        var normalCast = new BattleSkillCastInfo(
            "s1", "s1", "Slash", SkillKind.External, false, "anim.slash", null, "sfx.slash");
        var normalPlan = director.PlanSkill(hero, skill, normalCast, new BattleActionResult([], []), []);
        Assert.Equal(BattleSkillPresentationPlan.DefaultSkillNameDelaySeconds, normalPlan.SkillNameDelaySeconds);
        Assert.Equal(BattleSkillPresentationPlan.DefaultSkillImpactDelaySeconds, normalPlan.SkillImpactDelaySeconds);
        Assert.Equal(BattleSkillPresentationPlan.DefaultImpactFloatDelaySeconds, normalPlan.ImpactFloatDelaySeconds);
        Assert.False(normalPlan.ShowLegendOverlay);
        Assert.Equal("anim.slash", normalPlan.ImpactAnimationId);
        Assert.Equal("sfx.slash", normalPlan.AudioId);
        Assert.False(normalPlan.OverlapImpactTail);

        var legendNoScreen = normalCast with { IsLegend = true, ScreenEffectAnimationId = " " };
        Assert.False(director.PlanSkill(hero, skill, legendNoScreen, new BattleActionResult([], []), []).ShowLegendOverlay);

        var legendWithScreen = normalCast with { IsLegend = true, ScreenEffectAnimationId = "screen.legend" };
        Assert.True(director.PlanSkill(hero, skill, legendWithScreen, new BattleActionResult([], []), []).ShowLegendOverlay);

        var movePlan = director.PlanMove(hero, [hero.Position], false);
        Assert.False(movePlan.IsInstant);
        Assert.Equal(BattleMovePresentationPlan.DefaultStepDurationSeconds, movePlan.StepDurationSeconds);
        Assert.Equal(DefaultBattlePresentationDirector.DefaultRestDelaySeconds, director.ResolveRestDelaySeconds(hero, []));
    }

    [Fact]
    public void DefaultAndCustomPresentationDirectorsRespondToContinuousAutomation()
    {
        var repo = TestContentFactory.CreateRepository();
        var (state, _, hero, _) = CreateMinimalBattle(repo);
        var battle = new BattleDefinition { Id = "test.battle", Name = "Test", Background = "bg" };
        var skillDef = TestContentFactory.CreateExternalSkill("s1", animation: "anim.slash", audio: "sfx.slash");
        var skill = new ExternalSkillInstance(skillDef, hero.Character, active: true);
        var legendCast = new BattleSkillCastInfo(
            "s1", "s1", "Legend", SkillKind.External, true, "anim.slash", "screen.legend", "sfx.slash");

        var automation = new BattleAutomation(AutoBattle: false, Continuous: false);
        using var defaultDirector = new DefaultBattlePresentationDirectorFactory().Create(
            new BattlePresentationDirectorCreationContext(battle, state, repo, new GameConfig(), GetAutomation: () => automation));

        var standardPlan = defaultDirector.PlanSkill(hero, skill, legendCast, new BattleActionResult([], []), []);
        Assert.False(standardPlan.OverlapImpactTail);
        Assert.False(standardPlan.CompactImpact);
        Assert.True(standardPlan.ShowLegendOverlay);
        Assert.Equal(BattleMovePresentationPlan.DefaultStepDurationSeconds, defaultDirector.PlanMove(hero, [hero.Position], false).StepDurationSeconds);
        Assert.Equal(DefaultBattlePresentationDirector.DefaultRestDelaySeconds, defaultDirector.ResolveRestDelaySeconds(hero, []));

        automation = automation.ToggleContinuous();
        var continuousPlan = defaultDirector.PlanSkill(hero, skill, legendCast, new BattleActionResult([], []), []);
        Assert.False(continuousPlan.OverlapImpactTail);
        Assert.False(continuousPlan.CompactImpact);
        Assert.IsType<BattlePlaybackQueue>(defaultDirector.CreatePlaybackQueue());
        Assert.True(continuousPlan.ShowLegendOverlay);
        Assert.Equal(standardPlan.ScreenEffectAnimationId, continuousPlan.ScreenEffectAnimationId);
        Assert.Equal(standardPlan.ImpactAnimationId, continuousPlan.ImpactAnimationId);
        Assert.False(BattleSkillPresentationPlan.Continuous(legendCast with { ScreenEffectAnimationId = null }).ShowLegendOverlay);
        var ordinary = BattleSkillPresentationPlan.Continuous(legendCast with { IsLegend = false });
        Assert.False(ordinary.ShowLegendOverlay);
        Assert.True(ordinary.CompactImpact);
        Assert.Equal(BattleSkillPresentationPlan.DefaultContinuousSkillImpactDelaySeconds, continuousPlan.SkillImpactDelaySeconds);
        Assert.Equal(BattleSkillPresentationPlan.DefaultContinuousImpactFloatDelaySeconds, continuousPlan.ImpactFloatDelaySeconds);
        Assert.Equal(BattleMovePresentationPlan.Continuous(5).StepDurationSeconds, defaultDirector.PlanMove(hero, Enumerable.Repeat(hero.Position, 5).ToArray(), false).StepDurationSeconds);
        Assert.Equal(BattleMovePresentationPlan.DefaultStepDurationSeconds, defaultDirector.PlanMove(hero, [hero.Position], isRollback: true).StepDurationSeconds);
        Assert.Equal(DefaultBattlePresentationDirector.DefaultContinuousRestDelaySeconds, defaultDirector.ResolveRestDelaySeconds(hero, []));

        BattleAutomation? observedChange = null;
        var customDirector = new CustomContinuousDirector(defaultDirector, () => automation, changed => observedChange = changed);
        Assert.Null(((IBattlePresentationDirector)customDirector).CreatePlaybackQueue());
        customDirector.OnAutomationChanged(automation);
        Assert.Equal(automation, observedChange);

        var overriddenPlan = customDirector.PlanSkill(hero, skill, legendCast, new BattleActionResult([], []), []);
        Assert.False(overriddenPlan.OverlapImpactTail);
        Assert.True(overriddenPlan.ShowLegendOverlay);
        Assert.Equal(0.45d, overriddenPlan.SkillImpactDelaySeconds);
    }

    private sealed class CustomContinuousDirector(
        IBattlePresentationDirector inner,
        Func<BattleAutomation> getAutomation,
        Action<BattleAutomation> onChanged) : IBattlePresentationDirector
    {
        public BattleSkillPresentationPlan PlanSkill(
            BattleUnit actingUnit,
            SkillInstance skill,
            BattleSkillCastInfo skillCast,
            BattleActionResult actionResult,
            IReadOnlyList<BattleMessage> messages)
        {
            var plan = inner.PlanSkill(actingUnit, skill, skillCast, actionResult, messages);
            return getAutomation().Continuous
                ? plan with { SkillImpactDelaySeconds = 0.45d, ShowLegendOverlay = true, OverlapImpactTail = false }
                : plan;
        }

        public BattleMovePresentationPlan PlanMove(BattleUnit actingUnit, IReadOnlyList<GridPosition> path, bool isRollback) =>
            inner.PlanMove(actingUnit, path, isRollback);

        public double ResolveRestDelaySeconds(BattleUnit actingUnit, IReadOnlyList<BattleMessage> messages) =>
            inner.ResolveRestDelaySeconds(actingUnit, messages);

        public void OnBattleStarted() => inner.OnBattleStarted();
        public void OnStateCommitted(BattleInteractionState interaction) => inner.OnStateCommitted(interaction);
        public void OnMessagePresented(BattleMessage message) => inner.OnMessagePresented(message);
        public void OnBattleEnded(bool isWin) => inner.OnBattleEnded(isWin);
        public void OnAutomationChanged(BattleAutomation automation) => onChanged(automation);
        public void Dispose() => inner.Dispose();
    }

    [Fact]
    public void LoadFromStreamLoadsPluginReadsModDataReadsFieldsAndOverridesAiAndVoice()
    {
        var tempRoot = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "jyxr-plugin-test-" + Guid.NewGuid().ToString("N")));
        try
        {
            var baseModDir = CreateModDirectory(tempRoot.FullName, "base", ModType.Game, SaveImpact.Structural);
            var pluginModDir = CreateModDirectory(tempRoot.FullName, "ai-addon", ModType.Addon, SaveImpact.None,
                assemblies: ["bin/TestModPlugin.dll"]);
            var binDir = Directory.CreateDirectory(Path.Combine(pluginModDir, "bin"));
            var dataDir = Directory.CreateDirectory(Path.Combine(pluginModDir, "data"));
            File.Copy(ResolveTestPluginDllPath(), Path.Combine(binDir.FullName, "TestModPlugin.dll"));
            File.WriteAllText(Path.Combine(dataDir.FullName, "plugin-config.json"),
                """{"preferredSkillId":"custom_strike"}""");

            var dataRoot = ProjectDataRoot.FromPath(tempRoot.FullName);
            var loadout = new ModLoadout(
                new ModContext(dataRoot, baseModDir, new ModManifest("base", "Base", "1.0.0", ModType.Game, SaveImpact.Structural, Dependencies: [])),
                [new ModContext(dataRoot, pluginModDir, new ModManifest("ai-addon", "AI Addon", "1.0.0", ModType.Addon, SaveImpact.None,
                    Assemblies: ["bin/TestModPlugin.dll"], Dependencies: ["base"]))]);

            var repo = new JsonContentLoader().LoadFromPackage(new ContentPackage
            {
                Fields =
                [
                    new FieldDefinition
                    {
                        Id = "test.personality",
                        Target = "character",
                        Type = FieldType.Text,
                        Default = JsonSerializer.SerializeToElement("balanced")
                    }
                ]
            });
            var registry = ModRuntimeRegistry.CreateDefault();
            registry.Register<IBattleVoiceDirectorFactory>(new DefaultBattleVoiceDirectorFactory());
            registry.Register<IBattlePresentationDirectorFactory>(new DefaultBattlePresentationDirectorFactory());

            object tracker;
            Type trackerType;
            var effect = new CustomBattleEffectDefinition("ai-addon.cap", JsonSerializer.SerializeToElement(new { amount = 12 }));
            using (var host = ModRuntimeHost.LoadWithContent(loadout, effects =>
            {
                var scoped = new JsonContentLoader { BattleEffects = effects }.LoadFromPackage(new ContentPackage());
                effect.Resolve(scoped);
                Assert.True(effect.SupportsTiming(Core.Affix.HookTiming.BeforeDamageApplied));
                Assert.Throws<InvalidOperationException>(() => effect.Resolve(repo));
                return (repo, new GameConfig());
            }, registry))
            {
                var module = Assert.Single(host.LoadedModules);
                Assert.Equal("ai-addon", module.ModId);
                Assert.Equal("test.plugin", module.ModuleId);

                var (state, engine, hero, enemy) = CreateMinimalBattle(repo);
                var fields = new ModFieldState();
                var field = repo.Extensions.Fields["test.personality"];

                var agent = host.Services.GetRequired<IBattleAgentFactory>().Create(
                    new BattleAgentCreationContext(engine, state, repo, static _ => 10, fields));
                var strikePlan = agent.Decide(state, hero.Id);
                Assert.Equal(BattleMainActionKind.CastSkill, strikePlan.MainAction.Kind);
                Assert.Equal("custom_strike", strikePlan.MainAction.SkillId);
                Assert.Equal(enemy.Position, strikePlan.MainAction.TargetPosition);

                fields.Set(field, hero.Character.Definition.Id, ExpressionValue.FromString("pacifist"));
                var restPlan = agent.Decide(state, hero.Id);
                Assert.Equal(BattleMainActionKind.Rest, restPlan.MainAction.Kind);

                var voice = host.Services.GetRequired<IBattleVoiceDirectorFactory>().Create(
                    new BattleVoiceDirectorCreationContext(new GameConfig(), static (_, _) => true, static () => 0, new Random(0), ModFields: fields));
                voice.Speech(hero, "test");

                var battleDef = new BattleDefinition { Id = "test.battle", Name = "Test", Background = "bg" };
                var skillDef = TestContentFactory.CreateExternalSkill("custom_strike", animation: "anim.default", audio: "sfx.default");
                var skill = new ExternalSkillInstance(skillDef, hero.Character, active: true);
                var castInfo = BattleSkillCastInfo.Create(skill, skill);
                var actionResult = new BattleActionResult([enemy.Id], [enemy.Position], castInfo);
                using (var director = host.Services.GetRequired<IBattlePresentationDirectorFactory>().Create(
                           new BattlePresentationDirectorCreationContext(battleDef, state, repo, new GameConfig(), fields)))
                {
                    director.OnBattleStarted();
                    var defaultPlan = director.PlanSkill(hero, skill, castInfo, actionResult, []);
                    Assert.Equal("anim.default", defaultPlan.ImpactAnimationId);
                    Assert.Equal(BattleSkillPresentationPlan.DefaultSkillImpactDelaySeconds, defaultPlan.SkillImpactDelaySeconds);

                    fields.Set(field, hero.Character.Definition.Id, ExpressionValue.FromString("flashy"));
                    var flashyPlan = director.PlanSkill(hero, skill, castInfo, actionResult, []);
                    Assert.Equal("vfx.custom_slash", flashyPlan.ImpactAnimationId);
                    Assert.Equal(0.25d, flashyPlan.SkillImpactDelaySeconds);

                    var movePlan = director.PlanMove(hero, [hero.Position, enemy.Position], false);
                    Assert.Equal(BattleMovePresentationPlan.DefaultStepDurationSeconds, movePlan.StepDurationSeconds);

                    director.OnStateCommitted(new BattleInteractionState(BattleFlowStateKind.WaitingTimeline, new BattleUiCapabilities()));
                    director.OnMessagePresented(new BattleFact(BattleFactKind.Rested, hero.Id));
                    director.OnBattleEnded(true);
                }

                var disposedProp = host.Services.GetRegistrations().Single(r => r.ServiceType.Name == "PluginLifecycleTracker");
                Assert.Equal("ai-addon", disposedProp.OwnerModId);

                var session = new GameSession(new GameState(), repo, runtimeServices: host.Services);
                Assert.Same(host.Services, session.RuntimeServices);
                Assert.NotSame(registry, host.Services);
                trackerType = disposedProp.ServiceType;
                var method = typeof(ModRuntimeRegistry).GetMethod(nameof(ModRuntimeRegistry.GetRequired))!.MakeGenericMethod(trackerType);
                tracker = method.Invoke(host.Services, null)!;
            }
            Assert.IsType<DefaultBattleAgentFactory>(registry.GetRequired<IBattleAgentFactory>());
            Assert.True((bool)trackerType.GetProperty("Disposed")!.GetValue(tracker)!);
            Assert.Equal(2, (int)trackerType.GetProperty("Decisions")!.GetValue(tracker)!);
            Assert.Equal(1, (int)trackerType.GetProperty("VoiceCalls")!.GetValue(tracker)!);
            Assert.Equal(2, (int)trackerType.GetProperty("SkillPlans")!.GetValue(tracker)!);
            Assert.Equal(1, (int)trackerType.GetProperty("MovePlans")!.GetValue(tracker)!);
            Assert.Equal(1, (int)trackerType.GetProperty("BattleStarts")!.GetValue(tracker)!);
            Assert.Equal(1, (int)trackerType.GetProperty("StateCommits")!.GetValue(tracker)!);
            Assert.Equal(1, (int)trackerType.GetProperty("PresentedMessages")!.GetValue(tracker)!);
            Assert.Equal(1, (int)trackerType.GetProperty("BattleEnds")!.GetValue(tracker)!);
            Assert.True((bool)trackerType.GetProperty("PresentationDisposed")!.GetValue(tracker)!);
        }
        finally
        {
            tempRoot.Delete(recursive: true);
        }
    }

    [Fact]
    public void AllowCodeAssembliesFalseSkipsDllAndKeepsDefaults()
    {
        var tempRoot = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "jyxr-plugin-skip-" + Guid.NewGuid().ToString("N")));
        try
        {
            var baseModDir = CreateModDirectory(tempRoot.FullName, "base", ModType.Game, SaveImpact.Structural);
            var pluginModDir = CreateModDirectory(tempRoot.FullName, "ai-addon", ModType.Addon, SaveImpact.None,
                assemblies: ["bin/TestModPlugin.dll"]);
            var dataRoot = ProjectDataRoot.FromPath(tempRoot.FullName);
            var loadout = new ModLoadout(
                new ModContext(dataRoot, baseModDir, new ModManifest("base", "Base", "1.0.0", ModType.Game, SaveImpact.Structural, Dependencies: [])),
                [new ModContext(dataRoot, pluginModDir, new ModManifest("ai-addon", "AI Addon", "1.0.0", ModType.Addon, SaveImpact.None,
                    Assemblies: ["bin/TestModPlugin.dll"], Dependencies: ["base"]))]);

            var logger = new RecordingLogger();
            var registry = ModRuntimeRegistry.CreateDefault();
            registry.Register<IBattleVoiceDirectorFactory>(new DefaultBattleVoiceDirectorFactory());
            registry.Register<IBattlePresentationDirectorFactory>(new DefaultBattlePresentationDirectorFactory());

            using var host = ModRuntimeHost.Load(loadout, TestContentFactory.CreateRepository(), new GameConfig(),
                registry, logger, allowCodeAssemblies: false);

            Assert.Empty(host.LoadedModules);
            Assert.IsType<DefaultBattleAgentFactory>(host.Services.GetRequired<IBattleAgentFactory>());
            Assert.IsType<DefaultBattleVoiceDirectorFactory>(host.Services.GetRequired<IBattleVoiceDirectorFactory>());
            Assert.IsType<DefaultBattlePresentationDirectorFactory>(host.Services.GetRequired<IBattlePresentationDirectorFactory>());
            Assert.Contains(logger.Warnings, w => w.Contains("disabled", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            tempRoot.Delete(recursive: true);
        }
    }

    [Fact]
    public void MissingAssemblyThrowsFileNotFoundException()
    {
        var tempRoot = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "jyxr-plugin-missing-" + Guid.NewGuid().ToString("N")));
        try
        {
            var baseModDir = CreateModDirectory(tempRoot.FullName, "base", ModType.Game, SaveImpact.Structural);
            var pluginModDir = CreateModDirectory(tempRoot.FullName, "ai-addon", ModType.Addon, SaveImpact.None,
                assemblies: ["bin/DoesNotExist.dll"]);
            var dataRoot = ProjectDataRoot.FromPath(tempRoot.FullName);
            var loadout = new ModLoadout(
                new ModContext(dataRoot, baseModDir, new ModManifest("base", "Base", "1.0.0", ModType.Game, SaveImpact.Structural, Dependencies: [])),
                [new ModContext(dataRoot, pluginModDir, new ModManifest("ai-addon", "AI Addon", "1.0.0", ModType.Addon, SaveImpact.None,
                    Assemblies: ["bin/DoesNotExist.dll"], Dependencies: ["base"]))]);

            var error = Assert.Throws<FileNotFoundException>(() =>
                ModRuntimeHost.Load(loadout, TestContentFactory.CreateRepository(), new GameConfig()));
            Assert.Contains("ai-addon", error.Message);
            Assert.Contains("DoesNotExist.dll", error.Message);
        }
        finally
        {
            tempRoot.Delete(recursive: true);
        }
    }

    [Fact]
    public void IncompatibleApiVersionAndDuplicateModuleIdsAreRejected()
    {
        var repo = TestContentFactory.CreateRepository();
        var dataRoot = ProjectDataRoot.FromPath(Path.GetTempPath());
        var mod = new ModContext(dataRoot, Path.GetTempPath(),
            new ModManifest("bad", "Bad", "1.0.0", ModType.Addon, SaveImpact.None, Dependencies: []));
        var loadedIds = new HashSet<string>(StringComparer.Ordinal);
        var loadedModules = new List<LoadedModModuleInfo>();

        var error = Assert.Throws<InvalidOperationException>(() => ModRuntimeHost.RegisterModulesFromAssembly(
            typeof(ModRuntimePluginTests).Assembly,
            mod, [], ModRuntimeRegistry.CreateDefault(),
            NullDiagnosticLogger.Instance, loadedIds, loadedModules, "test.dll"));
        Assert.Contains("API version", error.Message);

        var tempRoot = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "jyxr-plugin-dup-" + Guid.NewGuid().ToString("N")));
        try
        {
            var baseModDir = CreateModDirectory(tempRoot.FullName, "base", ModType.Game, SaveImpact.Structural);
            var firstDir = CreateModDirectory(tempRoot.FullName, "first", ModType.Addon, SaveImpact.None, ["bin/TestModPlugin.dll"]);
            var secondDir = CreateModDirectory(tempRoot.FullName, "second", ModType.Addon, SaveImpact.None, ["bin/TestModPlugin.dll"]);
            var dllPath = ResolveTestPluginDllPath();
            File.Copy(dllPath, Path.Combine(Directory.CreateDirectory(Path.Combine(firstDir, "bin")).FullName, "TestModPlugin.dll"));
            File.Copy(dllPath, Path.Combine(Directory.CreateDirectory(Path.Combine(secondDir, "bin")).FullName, "TestModPlugin.dll"));

            var dupDataRoot = ProjectDataRoot.FromPath(tempRoot.FullName);
            var loadout = new ModLoadout(
                new ModContext(dupDataRoot, baseModDir, new ModManifest("base", "Base", "1.0.0", ModType.Game, SaveImpact.Structural, Dependencies: [])),
                [
                    new ModContext(dupDataRoot, firstDir, new ModManifest("first", "First", "1.0.0", ModType.Addon, SaveImpact.None,
                        Assemblies: ["bin/TestModPlugin.dll"], Dependencies: ["base"])),
                    new ModContext(dupDataRoot, secondDir, new ModManifest("second", "Second", "1.0.0", ModType.Addon, SaveImpact.None,
                        Assemblies: ["bin/TestModPlugin.dll"], Dependencies: ["base"]))
                ]);

            var registry = ModRuntimeRegistry.CreateDefault();
            registry.Register<IBattleVoiceDirectorFactory>(new DefaultBattleVoiceDirectorFactory());
            registry.Register<IBattlePresentationDirectorFactory>(new DefaultBattlePresentationDirectorFactory());
            var duplicateError = Assert.Throws<InvalidOperationException>(() =>
                ModRuntimeHost.Load(loadout, repo, new GameConfig(), registry));
            Assert.Contains("Duplicate mod module id", duplicateError.Message);
            Assert.Contains("test.plugin", duplicateError.Message);
        }
        finally
        {
            tempRoot.Delete(recursive: true);
        }
    }

    public sealed class WrongApiVersionModule : IModModule
    {
        public string ModuleId => "test.wrong-api";
        public int ApiVersion => ModModuleApi.CurrentVersion + 99;
        public void Register(ModRuntimeRegistry registry, ModModuleContext context) { }
    }

    private static (BattleState State, BattleEngine Engine, BattleUnit Hero, BattleUnit Enemy) CreateMinimalBattle(
        IContentRepository repo)
    {
        var heroDef = TestContentFactory.CreateCharacterDefinition("hero");
        var enemyDef = TestContentFactory.CreateCharacterDefinition("enemy");
        var hero = new BattleUnit("hero", TestContentFactory.CreateCharacterInstance("hero", heroDef), 1, new GridPosition(0, 0), BattleFacing.Right);
        var enemy = new BattleUnit("enemy", TestContentFactory.CreateCharacterInstance("enemy", enemyDef), 2, new GridPosition(2, 0), BattleFacing.Left);
        var state = new BattleState(new BattleGrid(11, 4), [hero, enemy]);
        var engine = new BattleEngine(
            buffResolver: repo.GetBuff,
            legendSkillsProvider: repo.GetLegendSkillsFor,
            skillMaxLevelResolver: static _ => 10,
            characterGrowTemplateResolver: character => repo.GetGrowTemplate(character.GrowTemplateId ?? "default"),
            characterMaxLevelResolver: static _ => 50);
        return (state, engine, hero, enemy);
    }

    [Theory]
    [InlineData("fail-register")]
    [InlineData("normal")]
    public void DisposedOrFailedBatchDoesNotPinPluginsOrChangeParent(string id)
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            File.Copy(ResolveTestPluginDllPath(), Path.Combine(dir.FullName, "test.dll"));
            var parent = ModRuntimeRegistry.CreateDefault();
            parent.Register<IBattlePresentationDirectorFactory>(new DefaultBattlePresentationDirectorFactory());
            var references = new List<WeakReference>();
            parent.Register<Action<WeakReference>>(references.Add);
            var root = ProjectDataRoot.FromPath(dir.FullName);
            var mod = new ModContext(root, dir.FullName, new ModManifest(id, id, "1", ModType.Game,
                SaveImpact.Structural, Assemblies: ["test.dll"], Dependencies: []));
            var child = LoadAndClose(mod, parent);
            Assert.Single(references);
            for (var i = 0; i < 12 && references[0].IsAlive; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
            Assert.False(references[0].IsAlive);
            Assert.IsType<DefaultBattleAgentFactory>(parent.GetRequired<IBattleAgentFactory>());
            if (child != null) Assert.Empty(child.GetRegistrations());
            GC.KeepAlive(child);
        }
        finally { dir.Delete(true); }
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static ModRuntimeRegistry? LoadAndClose(ModContext mod, ModRuntimeRegistry parent)
    {
        ModRuntimeHost Load() => ModRuntimeHost.LoadWithContent(new ModLoadout(mod, []), effects =>
        {
            var repo = new JsonContentLoader { BattleEffects = effects }.LoadFromPackage(new ContentPackage());
            var effect = new CustomBattleEffectDefinition(mod.ModId + ".cap", JsonSerializer.SerializeToElement(new { amount = 12 }));
            effect.Resolve(repo);
            var bad = new CustomBattleEffectDefinition(mod.ModId + ".cap", JsonSerializer.SerializeToElement(new { amount = 0 }));
            Assert.Contains("failed validation", Assert.Throws<InvalidOperationException>(() => bad.Resolve(repo)).Message);
            return (repo, new GameConfig());
        }, parent);
        if (mod.ModId == "fail-register")
        {
            var failure = Assert.Throws<InvalidOperationException>(Load);
            Assert.Contains("test.plugin", failure.Message);
            Assert.Contains("simulated failure", failure.Message);
            return null;
        }
        using var host = Load();
        Assert.Throws<InvalidOperationException>(() => host.Services.Register(new object()));
        Assert.Throws<InvalidOperationException>(() => host.Services.OnSessionCreated(_ => throw new Exception()));
        Assert.Throws<InvalidOperationException>(() => host.Services.Decorate<BattleRuleSet>(r => r, "late"));
        return host.Services;
    }

    [Theory]
    [InlineData("../x.dll")]
    [InlineData("/x.dll")]
    [InlineData("C:\\x.dll")]
    public void AssemblyPathsMustBeRelative(string invalid)
    {
        var manifest = new ModManifest("bad", "Bad", "1", ModType.Game,
            SaveImpact.Structural, Assemblies: [invalid], Dependencies: []);
        Assert.Throws<InvalidOperationException>(manifest.Validate);
    }

    [Fact]
    public void EntryIdentityCannotShadowHostEvenUnderAlias()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var file = Path.Combine(dir.FullName, "alias.dll");
            var mod = new ModContext(ProjectDataRoot.FromPath(dir.FullName), dir.FullName,
                new ModManifest("alias", "Alias", "1", ModType.Game, SaveImpact.Structural,
                    Assemblies: ["alias.dll"], Dependencies: []));
            ModRuntimeHost Load() => ModRuntimeHost.Load(new ModLoadout(mod, []),
                TestContentFactory.CreateRepository(), new GameConfig());
            File.WriteAllText(file, "invalid");
            Assert.Contains("alias.dll", Assert.Throws<BadImageFormatException>(Load).Message);
            File.Copy(typeof(IModModule).Assembly.Location, file, true);
            Assert.Throws<FileLoadException>(Load);
        }
        finally { dir.Delete(true); }
    }

    private static string ResolveTestPluginDllPath()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "engine-free-rpg.slnx")))
        {
            root = root.Parent;
        }

        Assert.NotNull(root);
        var configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        return Path.Combine(root!.FullName, "tests", "TestModPlugin", "bin", configuration, "net10.0", "TestModPlugin.dll");
    }

    private static string CreateModDirectory(string root, string id, ModType type, SaveImpact impact, string[]? assemblies = null)
    {
        var dir = Directory.CreateDirectory(Path.Combine(root, id));
        _ = assemblies;
        return dir.FullName;
    }

    private sealed class CallbackDisposable(Action onDispose) : IDisposable
    {
        public void Dispose() => onDispose();
    }

    private sealed class WrappingFactory(IBattleAgentFactory inner) : IBattleAgentFactory
    {
        public IBattleAgent Create(BattleAgentCreationContext context) => inner.Create(context);
    }

    private sealed class RecordingLogger : IDiagnosticLogger
    {
        public List<string> Warnings { get; } = [];
        public void Log(DiagnosticLogLevel level, string message, Exception? exception = null)
        {
            if (level == DiagnosticLogLevel.Warning) Warnings.Add(message);
        }
        public void Info(string message) { }
        public void Warning(string message) => Warnings.Add(message);
        public void Error(string message, Exception? exception = null) { }
    }
}
