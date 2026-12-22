using Game.Core.Affix;
using Game.Core.Model;
using Game.Core.Model.Skills;

namespace Game.Core.Battle;

internal sealed record BattleDamageApplicationResult(
    BattleUnit Target,
    int ActualAmount,
    bool SuppressHitEffects);

internal sealed class BattleDamageApplicationContext(
    BattleUnit source,
    BattleUnit target,
    SkillInstance? skill,
    int proposedAmount,
    bool isCritical)
{
    public BattleUnit Source { get; } = source;

    public BattleUnit Target { get; set; } = target;

    public SkillInstance? Skill { get; } = skill;

    public int ProposedAmount { get; set; } = proposedAmount;

    public bool IsCritical { get; } = isCritical;

    public bool SuppressHitEffects { get; set; }
}

internal sealed record BattleDamageTakenContext(
    BattleUnit Source,
    BattleUnit Target,
    SkillInstance? Skill,
    int IncomingAmount,
    int ActualAmount,
    bool IsCritical);

internal sealed class BattleDamageResolver(BattleEngine engine)
{
    public BattleDamageApplicationResult Apply(
        BattleState state,
        BattleUnit source,
        BattleUnit target,
        int amount,
        SkillInstance? skill = null,
        bool isCritical = false,
        bool runBeforeDamageApplied = true,
        bool runAfterDamageApplied = true,
        double lifestealRateBonus = 0d,
        HookTiming? eventTiming = null,
        string? detail = null,
        IReadOnlyList<BattleUnit>? skillTargets = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentOutOfRangeException.ThrowIfNegative(amount);

        var applicationContext = new BattleDamageApplicationContext(
            source,
            target,
            skill,
            amount,
            isCritical);
        if (runBeforeDamageApplied)
        {
            var application = engine.TriggerHooks(
                state,
                HookTiming.BeforeDamageApplied,
                target,
                context =>
                {
                    context.Source = source;
                    context.Target = target;
                    context.Skill = skill;
                    context.DamageAmount = amount;
                    context.IsCritical = isCritical;
                });
            applicationContext.ProposedAmount = Math.Max(0, application.DamageAmount ?? amount);
            applicationContext.Target = application.Target ?? target;
            applicationContext.SuppressHitEffects = application.SuppressHitEffects;
            if (application.AlreadyShared) skillTargets = null;
        }

        if (skillTargets != null && skill != null && applicationContext.Target == target &&
            applicationContext.ProposedAmount > 0 && target.IsAlive && state.AreEnemies(source, target))
        {
            var plan = new BattleProtection(state).Plan(source, target, skill, skillTargets);
            var reduced = plan.Reduced(applicationContext.ProposedAmount);
            if (reduced < applicationContext.ProposedAmount)
                plan.Aura!.Commit(state, target, applicationContext.ProposedAmount - reduced);
            applicationContext.ProposedAmount = reduced;
            var portion = plan.Portion(reduced);
            if (portion > 0 && plan.Transfer is { } guard &&
                Probability.RollChance(engine.RandomService, guard.Rule.Chance))
            {
                guard.Commit(state, target, portion);
                if (guard.Rule.Kind is ProtectionKind.Intercept or ProtectionKind.Escort)
                {
                    applicationContext.Target = guard.Owner;
                    applicationContext.ProposedAmount = portion;
                }
                else
                {
                    applicationContext.ProposedAmount -= portion;
                    engine.ApplyDirectDamage(state, source, guard.Owner, portion, detail: "分摊");
                }
            }
        }

        var actualAmount = applicationContext.Target.TakeDamage(applicationContext.ProposedAmount);
        BattleEngine.AddMessage(state, new BattleFact(
            BattleFactKind.Damaged,
            applicationContext.Target.Id,
            eventTiming,
            detail: detail ?? source.Id,
            damage: new BattleDamageEvent(actualAmount, isCritical, source.Id)));

        if (actualAmount > 0 && runAfterDamageApplied)
        {
            var takenContext = new BattleDamageTakenContext(
                source,
                applicationContext.Target,
                skill,
                applicationContext.ProposedAmount,
                actualAmount,
                isCritical);
            engine.TriggerHooks(state, HookTiming.OnDamageTaken, takenContext.Target, context =>
            {
                context.Source = takenContext.Source;
                context.Target = takenContext.Target;
                context.Skill = takenContext.Skill;
                context.DamageAmount = takenContext.ActualAmount;
                context.IsCritical = takenContext.IsCritical;
            });

            TryGainRageFromTakingDamage(state, takenContext.Source, takenContext.Target);

            if (!takenContext.Target.IsAlive)
            {
                engine.TriggerHooks(state, HookTiming.BeforeDefeated, takenContext.Target, context =>
                {
                    context.Source = takenContext.Source;
                    context.Target = takenContext.Target;
                    context.Skill = takenContext.Skill;
                    context.IncomingDamageAmount = takenContext.IncomingAmount;
                    context.DamageAmount = takenContext.ActualAmount;
                    context.IsCritical = takenContext.IsCritical;
                });

                if (!takenContext.Target.IsAlive)
                {
                    state.AddMessage(new BattleFact(
                        BattleFactKind.UnitDefeated,
                        takenContext.Target.Id,
                        HookTiming.OnDefeated,
                        takenContext.Source.Id));
                    engine.TriggerHooks(state, HookTiming.OnDefeated, takenContext.Target, context =>
                    {
                        context.Source = takenContext.Source;
                        context.Target = takenContext.Target;
                        context.Skill = takenContext.Skill;
                        context.IncomingDamageAmount = takenContext.IncomingAmount;
                        context.DamageAmount = takenContext.ActualAmount;
                        context.IsCritical = takenContext.IsCritical;
                    });
                    state.ScopedEffects.NotifyUnitDefeated(state, takenContext.Target);
                }
            }

            var lifestealRate = Math.Max(
                0d,
                takenContext.Source.GetStat(StatType.Lifesteal) + lifestealRateBonus);
            var dealt = engine.TriggerHooks(state, HookTiming.OnDamageDealt, takenContext.Source, context =>
            {
                context.Source = takenContext.Source;
                context.Target = takenContext.Target;
                context.Skill = takenContext.Skill;
                context.DamageAmount = takenContext.ActualAmount;
                context.IsCritical = takenContext.IsCritical;
                context.LifestealRate = lifestealRate;
            });

            ApplyLifesteal(state, takenContext, dealt.LifestealRate ?? lifestealRate);
        }

        return new BattleDamageApplicationResult(
            applicationContext.Target,
            actualAmount,
            applicationContext.SuppressHitEffects);
    }

    private void TryGainRageFromTakingDamage(BattleState state, BattleUnit source, BattleUnit target)
    {
        if (!state.AreEnemies(source, target))
        {
            return;
        }

        BattleRageGainResolver.TryGain(
            state,
            target,
            engine.RandomService,
            HookTiming.OnDamageTaken,
            "damaged");
    }

    private void ApplyLifesteal(BattleState state, BattleDamageTakenContext context, double rate)
    {
        if (context.Skill is null ||
            !context.Source.IsAlive ||
            context.Source.Team == context.Target.Team)
        {
            return;
        }

        var requestedAmount = (int)Math.Floor(context.ActualAmount * Math.Max(0d, rate));
        if (requestedAmount <= 0)
        {
            return;
        }

        var actualAmount = engine.RecoveryResolver.Apply(
            state,
            context.Source,
            context.Source,
            BattleRecoveryKind.Hp,
            requestedAmount).ActualAmount;
        if (actualAmount > 0)
        {
            BattleEngine.AddMessage(state, new BattleFact(
                BattleFactKind.Lifesteal,
                context.Source.Id,
                HookTiming.OnDamageDealt,
                lifesteal: new BattleLifestealEvent(actualAmount)));
        }
    }
}
