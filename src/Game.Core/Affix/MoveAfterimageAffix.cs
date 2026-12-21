using System.Collections.Frozen;
using System.Text.Json.Serialization;

namespace Game.Core.Affix;

public sealed record MoveAfterimageAffix(
    string Color = "原色",
    int Count = 2,
    float Opacity = 0.5f,
    double Seconds = 0.26,
    int Priority = 0) : AffixDefinition
{
    public static readonly FrozenDictionary<string, string> Palette = new Dictionary<string, string>
    {
        ["原色"] = "#ffffff", ["白"] = "#ffffff", ["银灰"] = "#bcc8dc", ["黑"] = "#101022",
        ["淡蓝"] = "#87ceff", ["蓝"] = "#386aff", ["冰蓝"] = "#b5faff", ["青"] = "#24dcec",
        ["青绿"] = "#32edb2", ["绿"] = "#58d959", ["金"] = "#ffbe32", ["黄"] = "#fff065",
        ["橙"] = "#ff8122", ["淡红"] = "#ff929a", ["红"] = "#ff303d", ["粉"] = "#ffa2dc",
        ["淡紫"] = "#ceafff", ["紫"] = "#a35bff"
    }.ToFrozenDictionary(StringComparer.Ordinal);

    [JsonIgnore]
    public string ColorName => Color is null ? "" :
        Color != "原色" && Color.EndsWith('色') ? Color[..^1] : Color;
}
