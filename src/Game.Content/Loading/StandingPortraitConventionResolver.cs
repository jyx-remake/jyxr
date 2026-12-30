using Game.Core.Abstractions;
using Game.Core.Definitions;

namespace Game.Content.Loading;

public sealed record StandingPortraitLookupEntry(
    string Reference,
    StandingPortraitKind Kind,
    string? Expression);

public static class StandingPortraitConventionResolver
{
    public const string StandingDirectory = "standing";
    public const string SceneDirectoryPath = "res://assets/standing";

    public static IReadOnlyList<string> GetCandidateKeys(
        string? characterId,
        string? portraitReference,
        IContentRepository contentRepository)
    {
        ArgumentNullException.ThrowIfNull(contentRepository);

        var keys = new List<string>(2);
        var seen = new HashSet<string>(StringComparer.Ordinal);

        if (!string.IsNullOrWhiteSpace(portraitReference))
        {
            var resolution = MediaReferenceResolver.Resolve(
                portraitReference,
                MediaAssetKind.Texture,
                contentRepository);
            if (resolution.IsSuccess && !string.IsNullOrWhiteSpace(resolution.AssetPath))
            {
                var stem = Path.GetFileNameWithoutExtension(resolution.AssetPath);
                if (IsValidKeySegment(stem) && seen.Add(stem))
                {
                    keys.Add(stem);
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(characterId))
        {
            var trimmedId = characterId.Trim();
            if (IsValidKeySegment(trimmedId) && seen.Add(trimmedId))
            {
                keys.Add(trimmedId);
            }
        }

        return keys;
    }

    public static IReadOnlyList<StandingPortraitLookupEntry> GetCandidateLookupEntries(
        IReadOnlyList<string> candidateKeys,
        string? expression = null)
    {
        ArgumentNullException.ThrowIfNull(candidateKeys);

        var normalizedExpression = string.IsNullOrWhiteSpace(expression) ? null : expression.Trim();
        var entries = new List<StandingPortraitLookupEntry>(
            candidateKeys.Count * (normalizedExpression is null ? 2 : 4));

        if (normalizedExpression is not null && IsValidKeySegment(normalizedExpression))
        {
            foreach (var key in candidateKeys)
            {
                if (!IsValidKeySegment(key))
                {
                    continue;
                }

                var variantName = $"{key}_{normalizedExpression}";
                entries.Add(new StandingPortraitLookupEntry(
                    $"{SceneDirectoryPath}/{variantName}.tscn",
                    StandingPortraitKind.Scene,
                    normalizedExpression));
                entries.Add(new StandingPortraitLookupEntry(
                    $"{StandingDirectory}/{variantName}",
                    StandingPortraitKind.Texture,
                    normalizedExpression));
            }
        }

        foreach (var key in candidateKeys)
        {
            if (!IsValidKeySegment(key))
            {
                continue;
            }

            entries.Add(new StandingPortraitLookupEntry(
                $"{SceneDirectoryPath}/{key}.tscn",
                StandingPortraitKind.Scene,
                normalizedExpression));
            entries.Add(new StandingPortraitLookupEntry(
                $"{StandingDirectory}/{key}",
                StandingPortraitKind.Texture,
                null));
        }

        return entries;
    }

    public static string? ResolveSceneResourcePath(string asset)
    {
        var normalized = asset?.Trim() ?? string.Empty;
        if (normalized.Length == 0 || ValidateSceneReference(normalized) is not null)
        {
            return null;
        }

        return normalized.StartsWith("res://", StringComparison.Ordinal)
            ? normalized
            : $"res://assets/{normalized}";
    }

    public static string? ValidateSceneReference(string? asset)
    {
        var normalized = asset?.Trim() ?? string.Empty;
        if (normalized.Length == 0)
        {
            return "Scene asset path is empty.";
        }

        if (normalized.Contains('\\'))
        {
            return "Scene asset path must use forward slashes.";
        }

        string relative;
        if (normalized.StartsWith("res://", StringComparison.Ordinal))
        {
            relative = normalized["res://".Length..];
        }
        else if (normalized.StartsWith('/') || normalized.Contains(':'))
        {
            return "Absolute paths and unsupported URI schemes are not allowed.";
        }
        else
        {
            relative = normalized;
        }

        var segments = relative.Split('/');
        if (segments.Length == 0 || segments.Any(static segment =>
                segment.Length == 0 || segment is "." or ".."))
        {
            return "Scene asset path must contain valid non-relative segments separated by '/'.";
        }

        var extension = Path.GetExtension(segments[^1]);
        if (!extension.Equals(".tscn", StringComparison.OrdinalIgnoreCase) &&
            !extension.Equals(".scn", StringComparison.OrdinalIgnoreCase))
        {
            return $"Scene extension '{extension}' is not supported. Use '.tscn' or '.scn'.";
        }

        return null;
    }

    private static bool IsValidKeySegment(string value) =>
        !string.IsNullOrWhiteSpace(value) &&
        !value.Contains('/') &&
        !value.Contains('\\') &&
        !value.Contains(':') &&
        value is not ("." or "..");
}
