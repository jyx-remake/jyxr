using Game.Core.Model;

namespace Game.Core.Battle;

// One instance per battle. Queries are side-effect free. Only committed actions consume uses.
public interface IBattleTargetPolicy
{
    BattleUnit? RequiredTarget(BattleState state, BattleUnit attacker, GridPosition origin);
    void TargetCommitted(BattleState state, BattleUnit required);
    double Preference(BattleState state, BattleUnit attacker, GridPosition origin, BattleUnit target);
    DamageAllocation Allocate(BattleState state, BattleUnit target, IReadOnlyList<BattleUnit> affected, int amount);
    void DamageCommitted(BattleState state, DamageAllocation allocation);
}

public readonly record struct DamageAllocation(BattleUnit Recipient, int Amount,
    BattleUnit? Secondary = null, int SecondaryAmount = 0, string? UsageKey = null)
{
    public static DamageAllocation Preview(BattleState state, BattleUnit source, BattleUnit target,
        IReadOnlyList<BattleUnit> affected, int amount)
    {
        var direct = new DamageAllocation(target, amount);
        if (amount <= 0 || state.TargetPolicy == null || !state.AreEnemies(source, target)) return direct;
        var plan = state.TargetPolicy.Allocate(state, target, affected, amount);
        bool Valid(BattleUnit u) => u is { IsAlive: true } && u.Team == target.Team && state.Units.Contains(u);
        return Valid(plan.Recipient) && plan.Amount >= 0 && plan.SecondaryAmount >= 0 &&
            (long)plan.Amount + plan.SecondaryAmount <= amount &&
            (plan.Secondary == null ? plan.SecondaryAmount == 0 :
                plan.Secondary != plan.Recipient && Valid(plan.Secondary)) ? plan : direct;
    }
}
