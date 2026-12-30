namespace Game.Core.Model;

public sealed record BattleGridDimensions(int Width, int Height)
{
    public const int DefaultWidth = 11;
    public const int DefaultHeight = 4;
    public const int MinWidth = 1;
    public const int MinHeight = 1;
    public const int MaxWidth = 32;
    public const int MaxHeight = 20;

    public static BattleGridDimensions Default { get; } = new(DefaultWidth, DefaultHeight);

    public bool IsValid =>
        Width is >= MinWidth and <= MaxWidth &&
        Height is >= MinHeight and <= MaxHeight;

    public static BattleGridDimensions Resolve(
        BattleGridDimensions? battleGrid,
        BattleGridDimensions? configGrid) =>
        battleGrid ?? configGrid ?? Default;
}
