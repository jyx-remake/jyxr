using Game.Core.Abstractions;
using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Model.Skills;
using Game.Godot.Audio;
using Game.Presentation.Battle;
using Godot;

namespace Game.Godot.UI.Battle;

public sealed record BattleVisualPresenterContext(
    BattleScreen Screen,
    BattleBoardView Board,
    Control OverlayRoot,
    PackedScene LegendOverlayScene,
    BattleDefinition Battle,
    BattleState State,
    IBattleVoiceDirector Voices,
    IBattlePresentationDirector Director,
    IContentRepository ContentRepository,
    GameConfig Config,
    IModFieldReader ModFields,
    Action<string> AppendLog,
    Func<bool> IsCurrent)
{
    public IBattleStyle? Style { get; init; }
    public Guid BattleInstanceId { get; init; }
    public CancellationToken CancellationToken { get; init; }
    public Func<BattleAutomation>? GetAutomation { get; init; }
}

public interface IBattleVisualPresenter : IDisposable
{
    void OnBattleStarted();
    void OnUnitsCommitted(IReadOnlyList<BattleBoardUnitVisual> units);
    Task PlayMoveAsync(BattleUnit actingUnit, IReadOnlyList<GridPosition> path, BattleMovePresentationPlan plan);
    Task PlayMoveRollbackAsync(BattleUnit actingUnit, BattleMovePresentationPlan plan);
    Task PlayLegendOverlayAsync(
        BattleUnit actingUnit,
        BattleSkillCastInfo skillCast,
        BattleSkillPresentationPlan plan,
        Texture2D? portrait);
    Task PlaySkillImpactAsync(
        BattleUnit actingUnit,
        SkillInstance skill,
        BattleSkillCastInfo skillCast,
        BattleSkillPresentationPlan plan,
        IReadOnlyList<GridPosition> impactPositions,
        IReadOnlyList<BattleMessage> messages);
    void OnMessagePresented(BattleMessage message);
    void OnBattleEnded(bool isWin);
    void OnAutomationChanged(BattleAutomation automation) { }
}

public interface IBattleVisualPresenterFactory
{
    IBattleVisualPresenter Create(BattleVisualPresenterContext context);
}

public sealed class DefaultBattleVisualPresenterFactory : IBattleVisualPresenterFactory
{
    public IBattleVisualPresenter Create(BattleVisualPresenterContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return new DefaultBattleVisualPresenter(context);
    }
}

public class DefaultBattleVisualPresenter(BattleVisualPresenterContext context) : IBattleVisualPresenter
{
    protected BattleVisualPresenterContext Context => context;

    public virtual void OnBattleStarted()
    {
    }

    public virtual void OnUnitsCommitted(IReadOnlyList<BattleBoardUnitVisual> units)
    {
    }

    public virtual Task PlayMoveAsync(
        BattleUnit actingUnit,
        IReadOnlyList<GridPosition> path,
        BattleMovePresentationPlan plan) =>
        Context.Board.PlayUnitMoveAsync(
            actingUnit.Id,
            path,
            plan.IsInstant ? BattleMovementPresentationMode.Instant : BattleMovementPresentationMode.Step,
            plan.StepDurationSeconds);

    public virtual async Task PlayMoveRollbackAsync(
        BattleUnit actingUnit,
        BattleMovePresentationPlan plan)
    {
        await Context.Board.PlayUnitMoveAsync(
            actingUnit.Id,
            [actingUnit.Position],
            plan.IsInstant ? BattleMovementPresentationMode.Instant : BattleMovementPresentationMode.Step,
            plan.StepDurationSeconds);
        if (Context.IsCurrent()) Context.Board.ApplyUnitFacing(actingUnit.Id, actingUnit.Facing);
    }

    public virtual async Task PlayLegendOverlayAsync(
        BattleUnit actingUnit,
        BattleSkillCastInfo skillCast,
        BattleSkillPresentationPlan plan,
        Texture2D? portrait)
    {
        if (Context.LegendOverlayScene.Instantiate() is not BattleLegendOverlay overlay)
            throw new InvalidOperationException("Battle legend overlay scene root must be BattleLegendOverlay.");
        Context.OverlayRoot.AddChild(overlay);
        await overlay.PlayAsync(
            actingUnit.Character.Name,
            portrait,
            skillCast with { ScreenEffectAnimationId = plan.ScreenEffectAnimationId },
            Colors.Magenta);
    }

    public virtual Task PlaySkillImpactAsync(
        BattleUnit actingUnit,
        SkillInstance skill,
        BattleSkillCastInfo skillCast,
        BattleSkillPresentationPlan plan,
        IReadOnlyList<GridPosition> impactPositions,
        IReadOnlyList<BattleMessage> messages)
    {
        if (!string.IsNullOrWhiteSpace(plan.AudioId))
            AudioManager.Instance.PlaySfx(
                plan.AudioId,
                limitConcurrency: plan.OverlapImpactTail || Context.GetAutomation?.Invoke().Continuous == true);
        return Context.Board.PlaySkillImpactAsync(impactPositions, plan.ImpactAnimationId, plan.CompactImpact);
    }

    public virtual void OnMessagePresented(BattleMessage message)
    {
    }

    public virtual void OnBattleEnded(bool isWin)
    {
    }

    public virtual void OnAutomationChanged(BattleAutomation automation)
    {
    }

    public virtual void Dispose()
    {
        GC.SuppressFinalize(this);
    }
}
