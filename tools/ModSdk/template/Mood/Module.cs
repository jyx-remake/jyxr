using System.Text.Json;
using Game.Application;
using Game.Application.Mods;
using Game.Core.Battle;
using Game.Core.Model;
using Game.Core.Model.Skills;
using Game.Presentation.Battle;

public sealed class MoodModule : IModModule
{
    public int ApiVersion => ModModuleApi.CurrentVersion;
    public string ModuleId => "mood.logic";

    public void Register(ModRuntimeRegistry registry, ModModuleContext context)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(context.Mod.DataDirectoryPath, "private.json")));
        var config = doc.RootElement;
        var actor = config.GetProperty("actor").GetString()!;
        var threshold = config.GetProperty("threshold").GetDouble();
        var voice = config.GetProperty("voice").GetString();
        var impact = config.GetProperty("impact").GetString();
        var audio = config.GetProperty("audio").GetString();
        var field = context.ContentRepository.Extensions.Fields["mood.aggression"];
        var owner = context.Mod.ModId;

        bool Active(IModFieldReader? fields) => fields?.Read(field, actor).Number >= threshold;
        bool Applies(BattleUnit unit, IModFieldReader? fields) => unit.Character.Definition.Id == actor && Active(fields);

        registry.Decorate<IBattleAgentFactory>(inner => new AiFactory(inner, actor, Active), owner);
        registry.Decorate<IBattleVoiceDirectorFactory>(inner => new VoiceFactory(inner, Applies, voice), owner);
        registry.Decorate<IBattlePresentationDirectorFactory>(inner =>
            new DirectorFactory(inner, Applies, impact, audio), owner);
        registry.Decorate<BattleRuleSet>(rules => rules.Then(owner, input =>
            input.Kind == BattleRuleValue.SkillDamage && input.Source?.DefinitionId == actor && Active(input.Fields)
                ? Math.Floor(input.Value * 1.1) : input.Value), owner);

        const string counter = "mood.changes";
        registry.RegisterState(new(counter, 1, value =>
        {
            if (value.GetInt64() < 0) throw new InvalidOperationException("Negative counter.");
        }));
        registry.OnSessionCreated(session => session.Events.Subscribe<ModFieldsChangedEvent>(message =>
        {
            if (!message.Changes.Any(change => change.Key.Id == field.Id)) return;
            var count = session.States.Read(counter)?.GetInt64() ?? 0;
            session.States.Write(counter, JsonSerializer.SerializeToElement(count + 1));
        }));
    }

    private sealed class AiFactory(IBattleAgentFactory inner, string actor, Func<IModFieldReader?, bool> active)
        : IBattleAgentFactory
    {
        public IBattleAgent Create(BattleAgentCreationContext context) =>
            new Agent(inner.Create(context), actor, () => active(context.ModFields), context.Engine);
    }

    private sealed class Agent(IBattleAgent fallback, string actor, Func<bool> active, BattleEngine engine) : IBattleAgent
    {
        public BattleTurnPlan Decide(BattleState state, string unitId)
        {
            var unit = state.GetUnit(unitId);
            if (unit.Character.Definition.Id != actor) return fallback.Decide(state, unitId);
            if (!active()) return new(unitId, unit.Position, BattleMainActionPlan.Rest());
            return new BattleTurnCandidateGenerator(engine).Generate(state, unitId)
                .OrderByDescending(x => x.EnemyDamage).ThenBy(x => x.DistanceToNearestEnemy)
                .FirstOrDefault()?.Plan ?? fallback.Decide(state, unitId);
        }
    }

    private sealed class VoiceFactory(IBattleVoiceDirectorFactory inner,
        Func<BattleUnit, IModFieldReader?, bool> applies, string? prefix) : IBattleVoiceDirectorFactory
    {
        public IBattleVoiceDirector Create(BattleVoiceDirectorCreationContext c) =>
            new Voice(inner.Create(c), (unit, cast) => applies(unit, c.ModFields) && prefix != null &&
                c.Play($"{prefix}.{cast.ResolvedSkillId}", BattleVoicePriority.Skill));
    }

    private sealed class Voice(IBattleVoiceDirector inner, Func<BattleUnit, BattleSkillCastInfo, bool> play)
        : IBattleVoiceDirector, IDisposable
    {
        public void Cast(BattleUnit unit, BattleSkillCastInfo skill, IReadOnlyList<BattleMessage> messages)
        {
            if (!play(unit, skill)) inner.Cast(unit, skill, messages);
        }

        public void Speech(BattleUnit unit, string text) => inner.Speech(unit, text);
        public void React(BattleUnit unit, bool defeated) => inner.React(unit, defeated);
        public void Dispose() => (inner as IDisposable)?.Dispose();
    }

    private sealed class DirectorFactory(IBattlePresentationDirectorFactory inner,
        Func<BattleUnit, IModFieldReader?, bool> applies, string? impact, string? audio) : IBattlePresentationDirectorFactory
    {
        public IBattlePresentationDirector Create(BattlePresentationDirectorCreationContext c) =>
            new Director(inner.Create(c), unit => applies(unit, c.ModFields), impact, audio);
    }

    private sealed class Director(IBattlePresentationDirector inner, Func<BattleUnit, bool> applies,
        string? impact, string? audio) : IBattlePresentationDirector
    {
        public BattleSkillPresentationPlan PlanSkill(BattleUnit unit, SkillInstance skill, BattleSkillCastInfo cast,
            BattleActionResult action, IReadOnlyList<BattleMessage> messages)
        {
            var plan = inner.PlanSkill(unit, skill, cast, action, messages);
            if (!applies(unit)) return plan;
            return plan with
            {
                SkillNameDelaySeconds = .02, SkillImpactDelaySeconds = cast.IsLegend ? .30 : .12,
                ImpactFloatDelaySeconds = .04, ShowLegendOverlay = false,
                ImpactAnimationId = impact ?? plan.ImpactAnimationId, AudioId = audio ?? plan.AudioId
            };
        }

        public BattleMovePresentationPlan PlanMove(BattleUnit unit, IReadOnlyList<GridPosition> path, bool rollback) =>
            applies(unit) ? new(!rollback, .05) : inner.PlanMove(unit, path, rollback);
        public double ResolveRestDelaySeconds(BattleUnit unit, IReadOnlyList<BattleMessage> messages) =>
            applies(unit) ? .01 : inner.ResolveRestDelaySeconds(unit, messages);
        public void OnBattleStarted() => inner.OnBattleStarted();
        public void OnStateCommitted(BattleInteractionState state) => inner.OnStateCommitted(state);
        public void OnMessagePresented(BattleMessage message) => inner.OnMessagePresented(message);
        public void OnBattleEnded(bool won) => inner.OnBattleEnded(won);
        public void Dispose() => inner.Dispose();
    }
}
