using Game.Core.Battle;
using Game.Core.Definitions;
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
    IBattleVoiceDirector voices,
    BattleBoardView board,
    Control overlayRoot,
    PackedScene legendOverlayScene,
    Func<BattleEventPresenter> eventPresenter)
{
    private const double SkillNameDelay = 0.1d;
    private const double SkillImpactDelay = 0.8d;
    private const double ImpactFloatDelay = 0.1d;
    private const BattleMovementPresentationMode MovementMode = BattleMovementPresentationMode.Step;
    private readonly BattleBoardView _board = board;
    private Presentation? _active;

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
            case BattleCue { Kind: BattleCueKind.SpeechRequested } cue:
                presentation.EnqueueImpact(() => eventPresenter().PresentImmediate(cue));
                return true;
            case BattleFact { Kind: BattleFactKind.Damaged or BattleFactKind.UnitDefeated or BattleFactKind.BuffApplied or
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

    public async Task PlayMoveAsync(BattleUnit unit, IReadOnlyList<GridPosition> path)
    {
        await _board.PlayUnitMoveAsync(unit.Id, path, MovementMode);
    }

	public async Task PlayMoveRollbackAsync(BattleUnit unit)
	{
		await _board.PlayUnitMoveAsync(unit.Id, [unit.Position], MovementMode);
		_board.ApplyUnitFacing(unit.Id, unit.Facing);
	}

    public async Task PlaySkillAsync(
        BattleUnit unit,
        SkillInstance skill,
        BattleCommandResult<BattleActionResult> result)
    {
        var action = result.Value ?? throw new InvalidOperationException("Successful skill command has no action result.");
        _board.ApplyUnitFacing(unit.Id, unit.Facing);
        _active = new Presentation(
            this,
            unit,
            voices,
            result.Messages,
            AssetResolver.LoadTexture(unit.Character.Portrait),
            action.SkillCast ?? BattleSkillCastInfo.Create(skill, skill),
            action.ImpactedPositions);
        var presentationTask = _active.RunAsync();
        eventPresenter().AppendMessages(result.Messages);
        try { await presentationTask; }
        finally
        {
            _active = null;
        }
    }

    private async Task WaitAsync(double seconds)
    {
        if (seconds > 0d)
            await owner.ToSignal(owner.GetTree().CreateTimer(seconds), SceneTreeTimer.SignalName.Timeout);
    }

    private async Task ShowLegendOverlayAsync(string unitName, Texture2D? portrait, BattleSkillCastInfo skill)
    {
        if (legendOverlayScene.Instantiate() is not BattleLegendOverlay overlay)
            throw new InvalidOperationException("Battle legend overlay scene root must be BattleLegendOverlay.");
        overlayRoot.AddChild(overlay);
        await overlay.PlayAsync(unitName, portrait, skill, Colors.Magenta);
    }

    private sealed class Presentation(
        BattleSkillPresentationController controller,
        BattleUnit actor,
        IBattleVoiceDirector voiceDirector,
        IReadOnlyList<BattleMessage> messages,
        Texture2D? portrait,
        BattleSkillCastInfo skillCast,
        IReadOnlyList<GridPosition> impacts)
    {
        private readonly List<Action> _skillNameActions = [];
        private readonly List<Action> _impactActions = [];
        private readonly List<Action> _impactFloatActions = [];
        public string ActingUnitId { get; } = actor.Id;
        public BattleSkillCastInfo SkillCast { get; } = skillCast;
        public void EnqueueSkillName(Action action) => _skillNameActions.Add(action);
        public void EnqueueImpact(Action action) => _impactActions.Add(action);
        public void EnqueueImpactFloat(Action action) => _impactFloatActions.Add(action);

        public async Task RunAsync()
        {
            if (SkillCast.IsLegend)
            {
                voiceDirector.Cast(actor, SkillCast, messages);
                var effects = GameRoot.Config.LegendEffectSfxIds;
                if (effects.Count > 0) AudioManager.Instance.PlaySfx(effects[Random.Shared.Next(effects.Count)]);
                if (!string.IsNullOrWhiteSpace(SkillCast.ScreenEffectAnimationId))
                    await controller.ShowLegendOverlayAsync(actor.Character.Name, portrait, SkillCast);
            }
            controller._board.PlayAttack(ActingUnitId);
            await controller.WaitAsync(SkillNameDelay);
            if (!SkillCast.IsLegend) voiceDirector.Cast(actor, SkillCast, messages);
            Flush(_skillNameActions);
            await controller.WaitAsync(SkillImpactDelay - SkillNameDelay);
            if (!string.IsNullOrWhiteSpace(SkillCast.AudioId)) AudioManager.Instance.PlaySfx(SkillCast.AudioId);
            var impactTask = controller._board.PlaySkillImpactAsync(impacts, SkillCast.ImpactAnimationId);
            Flush(_impactActions);
            await controller.WaitAsync(ImpactFloatDelay);
            Flush(_impactFloatActions);
            await impactTask;
        }

        private static void Flush(List<Action> actions)
        {
            foreach (var action in actions) action();
            actions.Clear();
        }
    }
}
