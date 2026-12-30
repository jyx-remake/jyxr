using System.Text.Json;
using Game.Application.Mods;
using Game.Core.Battle;
using Game.Core.Affix;
using Game.Core.Model;
using Game.Core.Model.Skills;
using Game.Presentation.Battle;

namespace TestModPlugin;

public sealed class TestPluginModule : IModModule
{
    public int ApiVersion => ModModuleApi.CurrentVersion;
    public string ModuleId => "test.plugin";

    public void RegisterBattleEffects(ModBattleEffectRegistration effects) => effects.Register("cap", new Cap());

    private sealed record CapOptions([property: Positive] int Amount);

    private sealed class Cap : CustomBattleEffectHandler<CapOptions, IDamageApplicationEffectContext>
    {
        public override CapOptions ParseParameters(JsonElement parameters) => new(parameters.GetProperty("amount").GetInt32());
        public override IReadOnlySet<HookTiming> SupportedTimings { get; } =
            new HashSet<HookTiming> { HookTiming.BeforeDamageApplied };
        public override void Execute(IDamageApplicationEffectContext context, CapOptions options) => context.CapDamage(options.Amount);
    }

    public void Register(ModRuntimeRegistry registry, ModModuleContext context)
    {
        var preferredSkillId = ReadPreferredSkill(context.Mod.DataDirectoryPath);
        var state = new PluginLifecycleTracker();
        registry.RegisterDisposable(state);
        if (registry.TryGet<Action<WeakReference>>(out var observe))
            observe(new WeakReference(System.Runtime.Loader.AssemblyLoadContext.GetLoadContext(GetType().Assembly)));
        registry.Register(state, context.Mod.ModId);

        registry.Decorate<IBattleAgentFactory>(previous => new PluginBattleAgentFactory(previous, preferredSkillId, state), context.Mod.ModId);
        if (context.Mod.ModId == "fail-register") throw new InvalidOperationException("simulated failure");
        var voice = new PluginVoiceDirectorFactory(state);
        if (registry.TryGet<IBattleVoiceDirectorFactory>(out _))
            registry.Replace<IBattleVoiceDirectorFactory>(voice, context.Mod.ModId);
        else
            registry.Register<IBattleVoiceDirectorFactory>(voice, context.Mod.ModId);
        registry.Decorate<IBattlePresentationDirectorFactory>(
            previous => new PluginBattlePresentationDirectorFactory(previous, state),
            context.Mod.ModId);
    }

    private static string? ReadPreferredSkill(string dataDirectoryPath)
    {
        var configPath = Path.Combine(dataDirectoryPath, "plugin-config.json");
        if (!File.Exists(configPath))
        {
            return null;
        }

        using var document = JsonDocument.Parse(File.ReadAllText(configPath));
        return document.RootElement.TryGetProperty("preferredSkillId", out var property)
            ? property.GetString()
            : null;
    }

    public sealed class PluginLifecycleTracker : IDisposable
    {
        public bool Disposed { get; private set; }
        public int Decisions { get; set; }
        public int VoiceCalls { get; set; }
        public string? LastPersonality { get; set; }
        public int SkillPlans { get; set; }
        public int MovePlans { get; set; }
        public int PresentedMessages { get; set; }
        public int BattleStarts { get; set; }
        public int StateCommits { get; set; }
        public int BattleEnds { get; set; }
        public bool PresentationDisposed { get; set; }
        public void Dispose() => Disposed = true;
    }

    private sealed class PluginBattleAgentFactory(
        IBattleAgentFactory fallback,
        string? preferredSkillId,
        PluginLifecycleTracker tracker) : IBattleAgentFactory
    {
        public IBattleAgent Create(BattleAgentCreationContext context) =>
            new PluginBattleAgent(fallback.Create(context), context.ContentRepository, context.ModFields, preferredSkillId, tracker);
    }

    private sealed class PluginBattleAgent(
        IBattleAgent fallback,
        Game.Core.Abstractions.IContentRepository content,
        IModFieldReader? modFields,
        string? preferredSkillId,
        PluginLifecycleTracker tracker) : IBattleAgent
    {
        public BattleTurnPlan Decide(BattleState state, string unitId)
        {
            tracker.Decisions++;
            var unit = state.GetUnit(unitId);
            if (modFields is not null &&
                content.Extensions.Fields.TryGetValue("test.personality", out var field))
            {
                tracker.LastPersonality = modFields.Read(field, unit.Character.Definition.Id).Text;
            }

            if (string.Equals(tracker.LastPersonality, "pacifist", StringComparison.Ordinal))
            {
                return new BattleTurnPlan(unitId, unit.Position, BattleMainActionPlan.Rest());
            }

            if (!string.IsNullOrWhiteSpace(preferredSkillId))
            {
                var enemy = state.Units.FirstOrDefault(other => other.IsAlive && state.AreEnemies(unit, other));
                if (enemy is not null)
                {
                    return new BattleTurnPlan(unitId, unit.Position, BattleMainActionPlan.CastSkill(preferredSkillId, enemy.Position));
                }
            }

            return fallback.Decide(state, unitId);
        }
    }

    private sealed class PluginVoiceDirectorFactory(PluginLifecycleTracker tracker) : IBattleVoiceDirectorFactory
    {
        public IBattleVoiceDirector Create(BattleVoiceDirectorCreationContext context) => new PluginVoiceDirector(tracker);
    }

    private sealed class PluginVoiceDirector(PluginLifecycleTracker tracker) : IBattleVoiceDirector
    {
        public void Cast(BattleUnit unit, BattleSkillCastInfo skill, IReadOnlyList<BattleMessage> messages) => tracker.VoiceCalls++;
        public void Speech(BattleUnit unit, string text) => tracker.VoiceCalls++;
        public void React(BattleUnit unit, bool defeated) => tracker.VoiceCalls++;
    }

    private sealed class PluginBattlePresentationDirectorFactory(
        IBattlePresentationDirectorFactory fallback,
        PluginLifecycleTracker tracker) : IBattlePresentationDirectorFactory
    {
        public IBattlePresentationDirector Create(BattlePresentationDirectorCreationContext context) =>
            new PluginBattlePresentationDirector(
                fallback.Create(context),
                context.ContentRepository,
                context.ModFields,
                tracker);
    }

    private sealed class PluginBattlePresentationDirector(
        IBattlePresentationDirector inner,
        Game.Core.Abstractions.IContentRepository content,
        IModFieldReader? modFields,
        PluginLifecycleTracker tracker) : IBattlePresentationDirector
    {
        public BattleSkillPresentationPlan PlanSkill(
            BattleUnit actingUnit,
            SkillInstance skill,
            BattleSkillCastInfo skillCast,
            BattleActionResult actionResult,
            IReadOnlyList<BattleMessage> messages)
        {
            tracker.SkillPlans++;
            var plan = inner.PlanSkill(actingUnit, skill, skillCast, actionResult, messages);
            if (modFields is not null &&
                content.Extensions.Fields.TryGetValue("test.personality", out var field) &&
                string.Equals(modFields.Read(field, actingUnit.Character.Definition.Id).Text, "flashy", StringComparison.Ordinal))
            {
                return plan with
                {
                    SkillImpactDelaySeconds = 0.25d,
                    ImpactAnimationId = "vfx.custom_slash"
                };
            }

            return plan;
        }

        public BattleMovePresentationPlan PlanMove(BattleUnit actingUnit, IReadOnlyList<GridPosition> path, bool isRollback)
        {
            tracker.MovePlans++;
            return inner.PlanMove(actingUnit, path, isRollback);
        }

        public double ResolveRestDelaySeconds(BattleUnit actingUnit, IReadOnlyList<BattleMessage> messages) =>
            inner.ResolveRestDelaySeconds(actingUnit, messages);

        public void OnBattleStarted()
        {
            tracker.BattleStarts++;
            inner.OnBattleStarted();
        }

        public void OnStateCommitted(BattleInteractionState interaction)
        {
            tracker.StateCommits++;
            inner.OnStateCommitted(interaction);
        }

        public void OnMessagePresented(BattleMessage message)
        {
            tracker.PresentedMessages++;
            inner.OnMessagePresented(message);
        }

        public void OnBattleEnded(bool isWin)
        {
            tracker.BattleEnds++;
            inner.OnBattleEnded(isWin);
        }

        public void Dispose()
        {
            tracker.PresentationDisposed = true;
            inner.Dispose();
        }
    }
}
