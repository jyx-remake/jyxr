using Game.Core.Affix;
using Game.Core.Battle;

namespace Game.Presentation.Battle;

public sealed record HitMotion(float Recoil, float Flash, double Seconds);
public sealed record SkillMotion(float Windup, float Lunge, HitMotion Hit, HitMotion CriticalHit);
public sealed record ShieldMotion(string Color, float Opacity, double Seconds);
public sealed record TriggerMotion(string Animation, float Size, float Speed);

public interface IBattleMotion
{
    SkillMotion Resolve(BattleSkillCastInfo cast);
    ShieldMotion? Shield(string buffId) => null;
    TriggerMotion? Trigger((ProviderKind Kind, string Id, int Index) hook) => null;
}

// Implemented by the host's layer registry. Headless clients need no graphics assemblies.
public interface IBattleGraphicsBackend { }

public interface IBattleStyle
{
    bool Enabled { get; }
    event Action<bool>? EnabledChanged;
    SkillMotion Apply(BattleSkillCastInfo cast, SkillMotion motion);
    IReadOnlyList<Game.Core.Model.GridPosition> Impacts(IReadOnlyDictionary<string,Game.Core.Model.GridPosition> positions,
        BattleUnit actor, BattleSkillCastInfo cast, BattleActionResult action);
}
