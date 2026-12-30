using Game.Core.Model;

namespace Game.Application;

public delegate int ResourceGrowthRule(GameConfig config, int round);
public delegate RoundStartPlan RoundStartRule(int currentRound, bool restart);

public sealed record RoundStartPlan(int Round, int Silver, bool CarryChest = true, bool CarryTrialCount = true);

public static class ProgressionRules
{
    public static RoundStartPlan StartRound(int round, bool restart) =>
        new(restart ? round : checked(round + 1), 100);

    public static int ResourceLimit(GameConfig config, int round)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(round, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(config.MaxHpMp, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(config.MaxHpMpPerRound);
        ArgumentOutOfRangeException.ThrowIfNegative(config.MaxHpMpPerRoundGrowth);
        int completed = round - 1;
        return checked(config.MaxHpMp + completed * (config.MaxHpMpPerRound + completed * config.MaxHpMpPerRoundGrowth));
    }
}
