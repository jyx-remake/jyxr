using System.Security.Cryptography;
using Game.Application;
using Godot;

namespace Game.Godot.Resources;

// Godot reopens a PCK for each entry. Keep the user:// URI for native Android
// reads and use the absolute path only for System.IO.
internal sealed class AndroidPackCache(IDiagnosticLogger logger)
{
    private const string Root = "user://pack-cache/";
    private readonly string _directory = ProjectSettings.GlobalizePath(Root);
    private readonly HashSet<string> _active = [];

    public string? Prepare(string source)
    {
        try
        {
            Directory.CreateDirectory(_directory);
            using var input = File.OpenRead(source);
            var hash = SHA256.HashData(input);
            var name = Convert.ToHexStringLower(hash) + ".pck";
            var path = Path.Combine(_directory, name);
            if (_active.Contains(name)) return Root + name;

            if (!Matches(path, input.Length, hash))
            {
                using var storage = DirAccess.Open(Root);
                if (storage is null || storage.GetSpaceLeft() < (ulong)input.Length + 64 * 1024 * 1024)
                {
                    logger.Warning($"Insufficient cache space, loading '{source}' directly.");
                    return null;
                }

                // A partial copy must never become a mountable cache entry.
                var temp = path + ".tmp";
                try
                {
                    input.Position = 0;
                    using (var output = File.Create(temp)) input.CopyTo(output);
                    if (!Matches(temp, input.Length, hash))
                        throw new IOException("Pack changed during copy.");
                    File.Move(temp, path, overwrite: true);
                }
                finally
                {
                    File.Delete(temp);
                }
            }

            _active.Add(name);
            return Root + name;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            logger.Warning($"Cannot cache '{source}', loading directly: {error.Message}");
            return null;
        }
    }

    private static bool Matches(string path, long length, byte[] hash)
    {
        if (!File.Exists(path)) return false;
        using var file = File.OpenRead(path);
        return file.Length == length && SHA256.HashData(file).AsSpan().SequenceEqual(hash);
    }

    public void RemoveUnused()
    {
        try
        {
            if (!Directory.Exists(_directory)) return;
            foreach (var path in Directory.EnumerateFiles(_directory, "*.pck*"))
                if (!_active.Contains(Path.GetFileName(path))) File.Delete(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            logger.Warning($"Cannot clean Android pack cache: {error.Message}");
        }
    }
}
