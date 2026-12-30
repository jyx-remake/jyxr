namespace Game.Core.Battle;

internal static class BattleUnitSelectorResolver
{
    public static IReadOnlyList<BattleUnit> Resolve(
        BattleState state,
        BattleUnit contextUnit,
        BattleUnit source,
        IReadOnlyList<BattleUnit> primaryTargets,
        BattleUnitSelectorDefinition selector) =>
        selector switch
        {
            SelfBattleUnitSelectorDefinition => [contextUnit],
            SourceBattleUnitSelectorDefinition => [source],
            TargetBattleUnitSelectorDefinition => primaryTargets,
            AllUnitsBattleUnitSelectorDefinition => state.GetLivingUnits(),
            AllAlliesBattleUnitSelectorDefinition allAllies => state.GetLivingUnits()
                .Where(unit => unit.Team == contextUnit.Team)
                .Where(unit => allAllies.IncludeSelf || !string.Equals(unit.Id, contextUnit.Id, StringComparison.Ordinal))
                .ToList(),
            AllEnemiesBattleUnitSelectorDefinition => state.GetLivingUnits()
                .Where(unit => unit.Team != contextUnit.Team)
                .ToList(),
            NearbyAlliesBattleUnitSelectorDefinition nearbyAllies => state.GetLivingUnits()
                .Where(unit => unit.Team == contextUnit.Team)
                .Where(unit => nearbyAllies.IncludeSelf || !string.Equals(unit.Id, contextUnit.Id, StringComparison.Ordinal))
                .Where(unit => unit.Position.ManhattanDistanceTo(contextUnit.Position) <= nearbyAllies.Radius)
                .ToList(),
            NearbyEnemiesBattleUnitSelectorDefinition nearbyEnemies => state.GetLivingUnits()
                .Where(unit => unit.Team != contextUnit.Team)
                .Where(unit => unit.Position.ManhattanDistanceTo(contextUnit.Position) <= nearbyEnemies.Radius)
                .ToList(),
            ExplicitUnitsBattleUnitSelectorDefinition => throw new InvalidOperationException(
                "Explicit unit selectors require runtime member ids."),
            _ => throw new NotSupportedException($"Unsupported battle target selector '{selector.GetType().Name}'."),
        };

    public static bool ScopeContains(
        BattleUnit unit,
        BattleUnit? anchor,
        int team,
        BattleUnitSelectorDefinition selector,
        IReadOnlySet<string> explicitUnitIds)
    {
        return selector switch
        {
            AllUnitsBattleUnitSelectorDefinition => unit.IsAlive,
            AllAlliesBattleUnitSelectorDefinition allies => unit.IsAlive && unit.Team == team &&
                (allies.IncludeSelf || anchor is null || unit.Id != anchor.Id),
            AllEnemiesBattleUnitSelectorDefinition => unit.IsAlive && unit.Team != team,
            NearbyAlliesBattleUnitSelectorDefinition nearby when anchor is not null =>
                unit.IsAlive && unit.Team == team && (nearby.IncludeSelf || unit.Id != anchor.Id) &&
                unit.Position.ManhattanDistanceTo(anchor.Position) <= nearby.Radius,
            NearbyEnemiesBattleUnitSelectorDefinition nearby when anchor is not null =>
                unit.IsAlive && unit.Team != team &&
                unit.Position.ManhattanDistanceTo(anchor.Position) <= nearby.Radius,
            ExplicitUnitsBattleUnitSelectorDefinition => explicitUnitIds.Contains(unit.Id),
            SelfBattleUnitSelectorDefinition or SourceBattleUnitSelectorDefinition or TargetBattleUnitSelectorDefinition =>
                throw new InvalidOperationException($"Selector '{selector.GetType().Name}' is not stable for a scoped effect."),
            _ => throw new InvalidOperationException($"Selector '{selector.GetType().Name}' requires a living anchor."),
        };
    }
}
