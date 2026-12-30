using Game.Core.Battle;
using Game.Application;
using Game.Core.Model;
using Game.Presentation.Battle;
using Game.Core.Model.Skills;
using Game.Godot.Resources;
using Game.Godot.Audio;
using Godot;
using GameRoot = Game.Godot.Game;

namespace Game.Godot.UI.Battle;

internal sealed class BattleSkillPresentationController(
    BattleScreen owner,
    BattleRuntimeScope lifetime,
    IBattleVoiceDirector voices,
    BattleBoardView board,
    IBattlePresentationDirector director,
    Func<IBattleVisualPresenter> visualPresenterProvider,
    Func<BattleEventPresenter> eventPresenter,
    Func<bool>? isContinuous = null)
{
    private readonly BattleBoardView _board = board;
    private readonly IBattlePlaybackQueue? _queue = director.CreatePlaybackQueue() is { } playback
        ? lifetime.Own(playback) : null;
    private IBattlePlaybackQueue? ActiveQueue => IsContinuous ? _queue : null;
    public bool IsReserved(string id) => _queue?.IsBusy(id) == true;

    public async Task PaceTurnAsync(string actor, long ticks)
    {
        lifetime.Check();
        if (ActiveQueue is { } queue)
        {
            var delay = queue.TurnDelaySeconds(ticks);
            if (!BattleTiming.Valid(delay))
            {
                InvalidPlan("turn delay", queue);
                delay = BattlePlaybackQueue.Spacing(ticks);
            }
            await WaitAsync(delay);
            await lifetime.AwaitAsync(queue.WaitForTurnAsync(actor));
        }
        if (!IsContinuous) await FinishImpactsAsync();
    }

    private void ScheduleAction(IBattlePlaybackQueue queue, BattleUnit actor, IEnumerable<string> targets, IEnumerable<GridPosition> cells,
        Func<Task, Task> play)
    {
        var units = targets.Append(actor.Id).ToHashSet(StringComparer.Ordinal);
        var snapshot = owner.CaptureUnits(units);
        queue.Schedule(actor.Id, units, cells, async contact =>
        {
            lifetime.Check();
            await lifetime.AwaitAsync(play(contact));
            foreach (var visual in snapshot)
                _board.TryGetUnitView(visual.UnitId)?.Configure(visual);
        }, lifetime.Token);
    }

    private readonly List<Task> _overlappingImpacts = [];
    private Presentation? _active;
    private int _instantCount;
    private BattleRuntimeScope Lifetime => lifetime;
    private BattleLayerGroup? Layers => owner.Layers;
    private bool IsContinuous => isContinuous?.Invoke() == true;

    public async Task FinishImpactsAsync()
    {
        lifetime.Check();
        if (_queue is not null) await lifetime.AwaitAsync(_queue.DrainAsync());
        if (_overlappingImpacts.Count == 0) return;
        var pending = _overlappingImpacts.ToArray();
        _overlappingImpacts.Clear();
        await lifetime.AwaitAsync(Task.WhenAll(pending));
    }

    private void TrackImpact(Task impact)
    {
        _overlappingImpacts.RemoveAll(static task => task.IsCompleted);
        async Task ObserveAsync()
        {
            try
            {
                await lifetime.AwaitAsync(impact);
            }
            catch (OperationCanceledException) when (!lifetime.IsCurrent())
            {
            }
            catch (Exception error)
            {
                GameRoot.Logger.Error("Battle impact animation failed.", error);
            }
        }
        _overlappingImpacts.Add(ObserveAsync());
    }

    private static void InvalidPlan(string operation, object director) =>
        GameRoot.Logger.Warning($"Invalid {operation} from {director.GetType().FullName}. Using default timings.");

    private async Task PlayAnimationAsync(Task animation)
    {
        if (animation.IsCompleted && ++_instantCount >= 16)
        {
            _instantCount = 0;
            await owner.ToSignal(owner.GetTree(), SceneTree.SignalName.ProcessFrame);
        }
        await lifetime.AwaitAsync(animation);
    }

    private BattleMovePresentationPlan PlanMove(BattleUnit unit, IReadOnlyList<GridPosition> path, bool rollback)
    {
        lifetime.Check();
        var plan = director.PlanMove(unit, path, rollback);
        lifetime.Check();
        if (BattleTiming.Valid(plan)) return plan;
        InvalidPlan("movement", director);
        return BattleMovePresentationPlan.Default;
    }

    public bool IsResolving => _active is not null;

    public bool Schedule(BattleMessage message)
    {
        if (_active is not { } presentation) return false;
        switch (message)
        {
            case BattleFact { Kind: BattleFactKind.SkillCast } fact when
                fact.UnitId == presentation.ActingUnitId &&
                string.Equals(fact.SkillCast?.ResolvedSkillId ?? fact.Detail,
                    presentation.SkillCast.ResolvedSkillId, StringComparison.Ordinal):
                presentation.EnqueueSkillName(() => eventPresenter().PresentImmediate(fact));
                return true;
            case BattleCue { Kind: BattleCueKind.SpeechRequested or BattleCueKind.HookActivated } cue:
                presentation.EnqueueImpact(() => eventPresenter().PresentImmediate(cue));
                return true;
            case BattleFact { Kind: BattleFactKind.RageChanged or BattleFactKind.DefeatPrevented or
                BattleFactKind.Damaged or BattleFactKind.UnitDefeated or BattleFactKind.BuffApplied or
                BattleFactKind.BuffResisted or BattleFactKind.BuffRemoved or BattleFactKind.BuffReduced or BattleFactKind.Healed or
                BattleFactKind.Lifesteal or BattleFactKind.MpDamaged or BattleFactKind.MpRecovered or BattleFactKind.ActionGaugeChanged or
                BattleFactKind.SkillCooldownsReset or
                BattleFactKind.Rested or BattleFactKind.ItemUsed or
                BattleFactKind.ActionSkipped or BattleFactKind.SkillLeveledUp or BattleFactKind.CharacterLeveledUp } fact:
                presentation.EnqueueImpactFloat(() => eventPresenter().PresentImmediate(fact));
                return true;
            case BattleCue { Kind: BattleCueKind.FloatTextRequested } cue:
                presentation.EnqueueImpactFloat(() => eventPresenter().PresentImmediate(cue));
                return true;
            default:
                return false;
        }
    }

    public async Task PlayMoveAsync(BattleUnit unit, GridPosition origin, IReadOnlyList<GridPosition> path)
    {
        var plan = PlanMove(unit, path, rollback: false);
        var presenter = visualPresenterProvider();
        if (ActiveQueue is { } queue)
        {
            queue.Schedule(unit.Id, [], path.Prepend(origin), async contact =>
            {
                await lifetime.AwaitAsync(contact);
                await lifetime.AwaitAsync(presenter.PlayMoveAsync(unit, path, plan));
            }, lifetime.Token);
            return;
        }
        await PlayAnimationAsync(presenter.PlayMoveAsync(unit, path, plan));
    }

    public async Task PlayMoveRollbackAsync(BattleUnit unit)
    {
        var plan = PlanMove(unit, [unit.Position], rollback: true);
        await PlayAnimationAsync(visualPresenterProvider().PlayMoveRollbackAsync(unit, plan));
    }

    public Task PlayRestAsync(BattleUnit unit, IReadOnlyList<BattleMessage> messages)
    {
        lifetime.Check();
        var delay = director.ResolveRestDelaySeconds(unit, messages);
        if (!BattleTiming.Valid(delay))
        {
            InvalidPlan("rest", director);
            delay = DefaultBattlePresentationDirector.DefaultRestDelaySeconds;
        }
        if (ActiveQueue is { } queue)
        {
            ScheduleAction(queue, unit, messages.Select(m => m.UnitId), [unit.Position], async contact =>
            {
                await lifetime.AwaitAsync(contact);
                eventPresenter().AppendMessages(messages);
                await WaitAsync(delay);
            });
            return Task.CompletedTask;
        }
        eventPresenter().AppendMessages(messages);
        if (delay == 0) return PlayAnimationAsync(Task.CompletedTask);
        return WaitAsync(delay);
    }

    public async Task PlaySkillAsync(
        BattleUnit unit,
        SkillInstance skill,
        BattleCommandResult<BattleActionResult> result)
    {
        var action = result.Value ?? throw new InvalidOperationException("Successful skill command has no action result.");
        var skillCast = action.SkillCast ?? BattleSkillCastInfo.Create(skill, skill);
        lifetime.Check();
        var plan = director.PlanSkill(unit, skill, skillCast, action, result.Messages);
        lifetime.Check();
        if (!BattleTiming.Valid(plan))
        {
            InvalidPlan("skill", director);
            plan = BattleSkillPresentationPlan.Default(skillCast);
        }
        if (skillCast.IsLegend && IsContinuous && !GameRoot.UserSettings.Current.ContinuousLegendEffects)
            plan = plan with { ShowLegendOverlay = false, ScreenEffectAnimationId = null, ImpactAnimationId = null };
        var visualPresenter = visualPresenterProvider();
        var facing = unit.Facing;
        var presentation = new Presentation(
            this,
            visualPresenter,
            unit,
            skill,
            voices,
            result.Messages,
            plan.ShowLegendOverlay ? AssetResolver.LoadTexture(unit.Character.Portrait) : null,
            skillCast,
            plan,
            action);
        _active = presentation;
        try
        {
            eventPresenter().AppendMessages(result.Messages);
            lifetime.Check();
        }
        finally
        {
            _active = null;
        }

        if (ActiveQueue is { } queue && !plan.OverlapImpactTail)
        {
            var participants = action.AffectedUnitIds.Concat(result.Messages.Select(m => m.UnitId));
            var cells = action.ImpactedPositions.Append(unit.Position);
            ScheduleAction(queue, unit, participants, cells, contact =>
            {
                _board.ApplyUnitFacing(unit.Id, facing);
                return presentation.RunAsync(contact);
            });
            return;
        }
        if (_queue is not null) await lifetime.AwaitAsync(_queue.DrainAsync());
        _board.ApplyUnitFacing(unit.Id, facing);
        await PlayAnimationAsync(presentation.RunAsync());
    }

    private Task<AnimationLibrary?>? PrepareAnimationAsync(string? id) =>
        string.IsNullOrWhiteSpace(id) ? null : AssetResolver.PrepareSkillAnimationAsync(id, owner.GetTree());

    private async Task WaitAsync(double seconds)
    {
        lifetime.Check();
        if (seconds == 0) return;
        var timer = owner.GetTree().CreateTimer(seconds);
        var elapsed = new TaskCompletionSource();
        void Complete() => elapsed.TrySetResult();
        timer.Timeout += Complete;
        try { await elapsed.Task.WaitAsync(lifetime.Token); }
        finally { if (GodotObject.IsInstanceValid(timer)) timer.Timeout -= Complete; }
        lifetime.Check();
    }

    private sealed class Presentation(
        BattleSkillPresentationController controller,
        IBattleVisualPresenter visualPresenter,
        BattleUnit actor,
        SkillInstance skill,
        IBattleVoiceDirector voiceDirector,
        IReadOnlyList<BattleMessage> messages,
        Texture2D? portrait,
        BattleSkillCastInfo skillCast,
        BattleSkillPresentationPlan plan,
        BattleActionResult action)
    {
        private readonly List<Action> _skillNameActions = [];
        private readonly List<Action> _impactActions = [];
        private readonly List<Action> _impactFloatActions = [];
        public string ActingUnitId { get; } = actor.Id;
        public BattleSkillCastInfo SkillCast { get; } = skillCast;
        public void EnqueueSkillName(Action action) => _skillNameActions.Add(action);
        public void EnqueueImpact(Action action) => _impactActions.Add(action);
        public void EnqueueImpactFloat(Action action) => _impactFloatActions.Add(action);

        public async Task RunAsync(Task? contact = null)
        {
            // Let the wind-up and projectile cover loading time. Only the built-in
            // presenter is known to use these Godot libraries.
            var prepare = visualPresenter.GetType() == typeof(DefaultBattleVisualPresenter);
            var impactLibrary = prepare && action.ImpactedPositions.Count > 0
                ? controller.PrepareAnimationAsync(plan.ImpactAnimationId) : null;
            if (SkillCast.IsLegend)
            {
                var screenLibrary = prepare && plan.ShowLegendOverlay
                    ? controller.PrepareAnimationAsync(plan.ScreenEffectAnimationId) : null;
                if (screenLibrary is not null) await controller.Lifetime.AwaitAsync(screenLibrary);
                voiceDirector.Cast(actor, SkillCast, messages);
                var effects = GameRoot.Config.LegendEffectSfxIds;
                if (effects.Count > 0)
                    AudioManager.Instance.PlaySfx(
                        effects[Random.Shared.Next(effects.Count)],
                        limitConcurrency: plan.OverlapImpactTail || controller.IsContinuous);
                if (plan.ShowLegendOverlay)
                {
                    var overlay = visualPresenter.PlayLegendOverlayAsync(actor, SkillCast, plan, portrait);
                    GC.KeepAlive(screenLibrary);
                    if (contact is null) await controller.Lifetime.AwaitAsync(overlay);
                    else controller.TrackImpact(overlay);
                }
            }
            controller.Lifetime.Check();
            controller._board.PlayAttack(ActingUnitId);
            var nameDelay = Math.Max(0d, plan.SkillNameDelaySeconds);
            await controller.WaitAsync(nameDelay);
            if (!SkillCast.IsLegend) voiceDirector.Cast(actor, SkillCast, messages);
            Flush(_skillNameActions);
            if (contact is not null) await controller.Lifetime.AwaitAsync(contact);
            var impacts = action.ImpactedPositions;
            var cast = new BattleVisualCast(actor, SkillCast, plan, impacts, messages);
            var travel = controller.Layers?.Play(layer => layer.ProjectileAsync(cast)) ?? Task.CompletedTask;
            await controller.Lifetime.AwaitAsync(Task.WhenAll(travel,
                controller.WaitAsync(Math.Max(0d, plan.SkillImpactDelaySeconds - nameDelay))));
            if (GameRoot.Session.RuntimeServices.TryGet<IBattleStyle>(out var style) && style.Enabled)
                impacts = style.Impacts(controller._board.PresentedUnitPositions, actor, SkillCast, action);
            if (impactLibrary is not null) await controller.Lifetime.AwaitAsync(impactLibrary);
            var impactTask = visualPresenter.PlaySkillImpactAsync(actor, skill, SkillCast, plan, impacts, messages);
            GC.KeepAlive(impactLibrary);
            var layerEffects = controller.Layers?.Play(layer => layer.ImpactAsync(cast)) ?? Task.CompletedTask;
            Flush(_impactActions);
            await controller.WaitAsync(Math.Max(0d, plan.ImpactFloatDelaySeconds));
            Flush(_impactFloatActions);
            var tail = Task.WhenAll(impactTask, layerEffects);
            if (plan.OverlapImpactTail)
            {
                controller.TrackImpact(tail);
                controller.Lifetime.Check();
            }
            else
            {
                await controller.Lifetime.AwaitAsync(tail);
            }
        }

        private void Flush(List<Action> actions)
        {
            foreach (var action in actions)
            {
                controller.Lifetime.Check();
                action();
            }
            actions.Clear();
        }
    }
}
