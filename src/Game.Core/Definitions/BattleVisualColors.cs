using System.Collections.Frozen;

namespace Game.Core.Definitions;

public static class BattleVisualColors
{
    public static readonly FrozenDictionary<string, string> Palette = new Dictionary<string, string>
    {
        ["原色"] = "#ffffff", ["白"] = "#ffffff", ["银灰"] = "#bcc8dc", ["黑"] = "#101022",
        ["淡蓝"] = "#87ceff", ["蓝"] = "#386aff", ["冰蓝"] = "#b5faff", ["青"] = "#24dcec",
        ["青绿"] = "#32edb2", ["绿"] = "#58d959", ["金"] = "#ffbe32", ["黄"] = "#fff065",
        ["橙"] = "#ff8122", ["淡红"] = "#ff929a", ["红"] = "#ff303d", ["粉"] = "#ffa2dc",
        ["淡紫"] = "#ceafff", ["紫"] = "#a35bff"
    }.ToFrozenDictionary(StringComparer.Ordinal);

    public static string Normalize(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "";
        return name != "原色" && name.EndsWith('色') ? name[..^1] : name;
    }
}
