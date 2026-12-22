using System.Text.Json.Serialization;
using Game.Core.Model;
using Game.Core.Model.Skills;

namespace Game.Core.Definitions;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record BattleAiProfileDefinition(
    string Id, string Base = "均衡",
    int? Attack = null, int? Survival = null, int? Kill = null, int? AreaAttack = null,
    int? Control = null, int? Support = null, int? Protection = null, int? ResourceSaving = null,
    int? PreferredDistance = null, int? RestHpPercent = null,
    IReadOnlyDictionary<string, double>? SkillPreferences = null,
    IReadOnlyDictionary<WeaponType, double>? WeaponPreferences = null);

public sealed record BattleAiProfile(
    string Id, int Attack, int Survival, int Kill, int AreaAttack, int Control, int Support,
    int Protection, int ResourceSaving, int PreferredDistance, int RestHpPercent,
    IReadOnlyDictionary<string, double>? SkillPreferences = null,
    IReadOnlyDictionary<WeaponType, double>? WeaponPreferences = null)
{
    public static BattleAiProfile Balanced { get; } = new("均衡", 70, 60, 70, 60, 50, 40, 25, 35, 0, 30);

    public static IReadOnlyList<BattleAiProfile> Templates { get; } =
    [
        Balanced,
        new("狂战", 100, 10, 80, 90, 20, 0, 0, 0, 1, 5),
        new("稳健", 60, 90, 60, 50, 60, 50, 35, 85, 2, 45),
        new("刺客", 85, 60, 100, 20, 50, 10, 0, 20, 1, 20),
        new("游斗", 70, 90, 70, 40, 60, 20, 5, 40, 5, 35),
        new("控制", 50, 70, 50, 70, 100, 40, 30, 30, 3, 30),
        new("辅助", 30, 80, 30, 40, 40, 100, 65, 35, 4, 40),
        new("护卫", 60, 70, 50, 60, 50, 80, 100, 25, 1, 25)
    ];

    public BattleAiProfile Apply(BattleAiProfileDefinition d) => new(
        d.Id, d.Attack ?? Attack, d.Survival ?? Survival, d.Kill ?? Kill, d.AreaAttack ?? AreaAttack,
        d.Control ?? Control, d.Support ?? Support, d.Protection ?? Protection,
        d.ResourceSaving ?? ResourceSaving, d.PreferredDistance ?? PreferredDistance,
        d.RestHpPercent ?? RestHpPercent, d.SkillPreferences, d.WeaponPreferences);

    public double Preference(SkillInstance skill)
    {
        if (SkillPreferences is { } skills &&
            (skills.TryGetValue(skill.Id, out var value) || skills.TryGetValue(skill.SourceSkillId, out value)))
            return value;
        return WeaponPreferences?.GetValueOrDefault(skill.WeaponType, 1d) ?? 1d;
    }
}
