using System.Text.Json.Serialization;
using Game.Core.Definitions;

namespace Game.Core.Affix;

public sealed record MoveAfterimageAffix(
    string Color = "原色",
    int Count = 2,
    float Opacity = 0.5f,
    double Seconds = 0.26,
    int Priority = 0) : AffixDefinition
{
    [JsonIgnore]
    public string ColorName => BattleVisualColors.Normalize(Color);
}
