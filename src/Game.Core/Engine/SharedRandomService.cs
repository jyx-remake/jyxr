using Game.Core.Abstractions;

namespace Game.Core.Engine;

internal sealed class SharedRandomService : IRandomService
{
    public static SharedRandomService Instance { get; } = new();
    private SharedRandomService() { }
    public double NextDouble() => Random.Shared.NextDouble();
    public int Next(int minInclusive, int maxExclusive) => Random.Shared.Next(minInclusive, maxExclusive);
}
