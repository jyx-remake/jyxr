namespace Game.Tests;

// The source distribution excludes the entire mods directory. A specified or partial fixture must pass.
internal static class BaseModFixture
{
    private static readonly string? ExplicitPath = Environment.GetEnvironmentVariable("JYXR_TEST_BASE_MOD");
    internal static readonly string Mods = FindMods();
    public static string DirectoryPath => ExplicitPath ?? Path.Combine(Mods, "jyxr-base");
    public static string? MissingReason => ExplicitPath == null && !Directory.Exists(Mods)
        ? "Source distribution without mods. Set JYXR_TEST_BASE_MOD to run the base content checks."
        : null;

    private static string FindMods()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "engine-free-rpg.slnx")))
                return Path.Combine(dir.FullName, "mods");
        throw new DirectoryNotFoundException("Could not locate solution.");
    }
}

public sealed class BaseModFactAttribute : FactAttribute
{
    public BaseModFactAttribute() => Skip = BaseModFixture.MissingReason;
}

public sealed class BaseModTheoryAttribute : TheoryAttribute
{
    public BaseModTheoryAttribute() => Skip = BaseModFixture.MissingReason;
}
