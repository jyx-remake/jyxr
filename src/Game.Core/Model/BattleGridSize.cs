namespace Game.Core.Model;

public enum BattleGridSize
{
    Standard = 0,
    Large = 1,
}

public static class BattleGridSizeExtensions
{
    public static (int Width, int Height) Dimensions(this BattleGridSize size) => size switch
    {
        BattleGridSize.Large => (15, 5),
        _ => (11, 4),
    };
}
