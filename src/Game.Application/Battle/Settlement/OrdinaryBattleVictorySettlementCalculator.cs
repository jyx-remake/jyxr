using Game.Core.Abstractions;
using Game.Core.Engine;
using Game.Core;
using Game.Core.Battle;

namespace Game.Application;

public static class OrdinaryBattleVictorySettlementCalculator
{
    private const int DefaultPlayerTeam = 1;
    private const int MinimumExperiencePerMember = 5;
    private const int MinimumSilverReward = 10;

    public static OrdinaryBattleVictorySettlement Calculate(
        BattleState state,
        double goldDropChance,
        int playerTeam = DefaultPlayerTeam,
        int? rewardMemberCount = null,
        double experienceMultiplier = 1d,
        IRandomService? random = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentOutOfRangeException.ThrowIfLessThan(goldDropChance, 0d);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(goldDropChance, 1d);
        ArgumentOutOfRangeException.ThrowIfLessThan(experienceMultiplier, 0d);
        if (rewardMemberCount is not null)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(rewardMemberCount.Value);
        }

        var playerUnitCount = rewardMemberCount ?? state.InitialUnits.Count(unit => unit.Team == playerTeam);
        if (playerUnitCount <= 0)
        {
            if (rewardMemberCount is null)
            {
                throw new InvalidOperationException("Ordinary battle settlement requires at least one player-team unit.");
            }
        }

        var enemyUnits = state.InitialUnits
            .Where(unit => unit.Team != playerTeam)
            .ToArray();

        var totalExperienceBudget = enemyUnits.Sum(unit =>
            unit.Character.Growth.Character.Required(unit.Character.Level) / 15d);
        var baseExperiencePerMember = playerUnitCount > 0
            ? Math.Max(
                MinimumExperiencePerMember,
                (int)(totalExperienceBudget / playerUnitCount))
            : 0;
        var experiencePerMember = (int)Math.Round(baseExperiencePerMember * experienceMultiplier);

        var silver = Math.Max(
            MinimumSilverReward,
            enemyUnits.Sum(unit => (int)Math.Pow(1.2d, unit.Character.Level)));

        IReadOnlyList<RewardGrant> rewards = Probability.RollChance(random ?? SharedRandomService.Instance, goldDropChance)
            ? [new YuanbaoRewardGrant(1)]
            : [];

        if (playerUnitCount > 0)
            experiencePerMember = (int)state.Rules.Resolve(BattleRuleValue.VictoryExperience, experiencePerMember, 1_000_000);
        silver = (int)state.Rules.Resolve(BattleRuleValue.VictorySilver, silver, 1_000_000);
        return new OrdinaryBattleVictorySettlement(experiencePerMember, silver, rewards);
    }
}
