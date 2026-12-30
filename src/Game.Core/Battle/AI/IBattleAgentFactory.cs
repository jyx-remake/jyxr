using Game.Core.Abstractions;
using Game.Core.Model;
using Game.Core.Model.Skills;

namespace Game.Core.Battle;

public sealed record BattleAgentCreationContext(
    BattleEngine Engine,
    BattleState State,
    IContentRepository ContentRepository,
    Func<SkillInstance, int> SkillMaxLevelResolver,
    IModFieldReader? ModFields = null);

public interface IBattleAgentFactory
{
    IBattleAgent Create(BattleAgentCreationContext context);
}

public sealed class DefaultBattleAgentFactory : IBattleAgentFactory
{
    public IBattleAgent Create(BattleAgentCreationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return new BasicEnemyBattleAgent(
            new BattleTurnCandidateGenerator(context.Engine),
            new BattleAiPolicyResolver(context.SkillMaxLevelResolver));
    }
}
