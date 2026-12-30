using Game.Core.Abstractions;
using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Model.Skills;

namespace Game.Presentation.Battle;

public sealed record BattleSkillPresentationPlan(
    double SkillNameDelaySeconds,
    double SkillImpactDelaySeconds,
    double ImpactFloatDelaySeconds,
    bool ShowLegendOverlay,
    string? ImpactAnimationId,
    string? ScreenEffectAnimationId,
    string? AudioId,
    bool OverlapImpactTail = false)
{
    public bool CompactImpact { get; init; }
    public const double DefaultSkillNameDelaySeconds = 0.1d;
    public const double DefaultSkillImpactDelaySeconds = 0.8d;
    public const double DefaultImpactFloatDelaySeconds = 0.1d;
    public const double DefaultContinuousSkillImpactDelaySeconds = 0.18d;
    public const double DefaultContinuousImpactFloatDelaySeconds = 0d;

    public static BattleSkillPresentationPlan Default(BattleSkillCastInfo skillCast)
    {
        ArgumentNullException.ThrowIfNull(skillCast);
        return new BattleSkillPresentationPlan(
            DefaultSkillNameDelaySeconds,
            DefaultSkillImpactDelaySeconds,
            DefaultImpactFloatDelaySeconds,
            skillCast.IsLegend && !string.IsNullOrWhiteSpace(skillCast.ScreenEffectAnimationId),
            skillCast.ImpactAnimationId,
            skillCast.ScreenEffectAnimationId,
            skillCast.AudioId,
            OverlapImpactTail: false);
    }

    public static BattleSkillPresentationPlan Continuous(BattleSkillCastInfo skillCast) =>
        Default(skillCast) with
        {
            SkillNameDelaySeconds = .045d,
            SkillImpactDelaySeconds = DefaultContinuousSkillImpactDelaySeconds,
            ImpactFloatDelaySeconds = DefaultContinuousImpactFloatDelaySeconds,
            CompactImpact = !skillCast.IsLegend
        };
}

public sealed record BattleMovePresentationPlan(
    bool IsInstant,
    double StepDurationSeconds)
{
    public const double DefaultStepDurationSeconds = 0.3d;
    public const double DefaultContinuousStepDurationSeconds = 0.11d;
    public const double DefaultContinuousMaxMoveDurationSeconds = 0.42d;

    public static BattleMovePresentationPlan Default { get; } =
        new(false, DefaultStepDurationSeconds);

    public static BattleMovePresentationPlan Continuous(int stepCount) =>
        new(false, stepCount <= 0
            ? DefaultContinuousStepDurationSeconds
            : Math.Min(DefaultContinuousStepDurationSeconds, DefaultContinuousMaxMoveDurationSeconds / stepCount));
}

public sealed record BattlePresentationDirectorCreationContext(
    BattleDefinition Battle,
    BattleState State,
    IContentRepository ContentRepository,
    GameConfig Config,
    IModFieldReader? ModFields = null,
    Func<BattleAutomation>? GetAutomation = null);

public interface IBattlePresentationDirector : IDisposable
{
    IBattlePlaybackQueue? CreatePlaybackQueue() => null;
    BattleSkillPresentationPlan PlanSkill(
        BattleUnit actingUnit,
        SkillInstance skill,
        BattleSkillCastInfo skillCast,
        BattleActionResult actionResult,
        IReadOnlyList<BattleMessage> messages);

    BattleMovePresentationPlan PlanMove(
        BattleUnit actingUnit,
        IReadOnlyList<GridPosition> path,
        bool isRollback);

    double ResolveRestDelaySeconds(BattleUnit actingUnit, IReadOnlyList<BattleMessage> messages);

    void OnBattleStarted();
    void OnStateCommitted(BattleInteractionState interaction);
    void OnMessagePresented(BattleMessage message);
    void OnBattleEnded(bool isWin);
    void OnAutomationChanged(BattleAutomation automation) { }
}

public interface IBattlePresentationDirectorFactory
{
    IBattlePresentationDirector Create(BattlePresentationDirectorCreationContext context);
}

public sealed class DefaultBattlePresentationDirectorFactory : IBattlePresentationDirectorFactory
{
    public IBattlePresentationDirector Create(BattlePresentationDirectorCreationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return new DefaultBattlePresentationDirector(context.GetAutomation);
    }
}

public class DefaultBattlePresentationDirector : IBattlePresentationDirector
{
    public const double DefaultRestDelaySeconds = 0.2d;
    public const double DefaultContinuousRestDelaySeconds = 0.05d;
    private readonly Func<BattleAutomation>? _getAutomation;

    public DefaultBattlePresentationDirector() : this(null)
    {
    }

    public DefaultBattlePresentationDirector(Func<BattleAutomation>? getAutomation)
    {
        _getAutomation = getAutomation;
    }

    protected BattleAutomation CurrentAutomation => _getAutomation?.Invoke() ?? default;
    public virtual IBattlePlaybackQueue? CreatePlaybackQueue() => new BattlePlaybackQueue();
    protected bool IsContinuous => CurrentAutomation.Continuous;

    public virtual BattleSkillPresentationPlan PlanSkill(
        BattleUnit actingUnit,
        SkillInstance skill,
        BattleSkillCastInfo skillCast,
        BattleActionResult actionResult,
        IReadOnlyList<BattleMessage> messages) =>
        IsContinuous
            ? BattleSkillPresentationPlan.Continuous(skillCast)
            : BattleSkillPresentationPlan.Default(skillCast);

    public virtual BattleMovePresentationPlan PlanMove(
        BattleUnit actingUnit,
        IReadOnlyList<GridPosition> path,
        bool isRollback) =>
        !isRollback && IsContinuous
            ? BattleMovePresentationPlan.Continuous(path.Count)
            : BattleMovePresentationPlan.Default;

    public virtual double ResolveRestDelaySeconds(
        BattleUnit actingUnit,
        IReadOnlyList<BattleMessage> messages) =>
        IsContinuous ? DefaultContinuousRestDelaySeconds : DefaultRestDelaySeconds;

    public virtual void OnBattleStarted()
    {
    }

    public virtual void OnStateCommitted(BattleInteractionState interaction)
    {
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

public static class BattleTiming
{
    public const double MaxDelaySeconds = 30;
    public static bool Valid(double seconds) => seconds is >= 0 and <= MaxDelaySeconds;

    public static bool Valid(BattleSkillPresentationPlan? plan) =>
        plan != null && Valid(plan.SkillNameDelaySeconds) && Valid(plan.SkillImpactDelaySeconds) &&
        Valid(plan.ImpactFloatDelaySeconds) && plan.SkillImpactDelaySeconds >= plan.SkillNameDelaySeconds;

    public static bool Valid(BattleMovePresentationPlan? plan) =>
        plan != null && Valid(plan.StepDurationSeconds);
}
