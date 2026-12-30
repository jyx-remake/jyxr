namespace Game.Application;

public sealed record OrdinaryBattleVictorySettlement(
    int ExperiencePerMember,
    int Silver,
    IReadOnlyList<RewardGrant> Rewards);

/// <summary>Build the reward preview without applying any grants or changing session state.</summary>
public delegate OrdinaryBattleVictorySettlement BattleRewardRule(
    string battleId, Game.Core.Abstractions.IRandomService random, OrdinaryBattleVictorySettlement settlement);
