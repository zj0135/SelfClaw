using System.Globalization;

namespace SelfClaw.Core.Storage;

/// <summary>
/// Single source of truth for the generated-image storage layout and containment rules, mirroring
/// <see cref="AttachmentPathRules"/>: the writer, the asset URI resolver and the retention pass must
/// agree on them.
/// </summary>
public static class GeneratedImagePathRules
{
    public const string DayBucketFormat = "yyyyMMdd";

    private const string RootDirectoryName = "generated-images";

    public static string ResolveRoot(string appDataDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(appDataDirectory);
        return Path.Combine(appDataDirectory, RootDirectoryName);
    }

    /// <summary>Day-bucketed so the retention pass can drop whole folders without stat-ing every file.</summary>
    public static string CreateRelativePath(DateTimeOffset createdAtUtc, Guid id, string extension)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(extension);
        var day = createdAtUtc.UtcDateTime.ToString(DayBucketFormat, CultureInfo.InvariantCulture);
        return Path.Combine(day, id.ToString("N") + extension);
    }

    public static bool TryResolveContainedPath(string root, string relativePath, out string fullPath)
        => StoragePathContainment.TryResolveContainedPath(root, relativePath, out fullPath);

    public static bool TryResolveExistingFile(string root, string relativePath, out string fullPath)
        => StoragePathContainment.TryResolveExistingFile(root, relativePath, out fullPath);

    public static bool TryCreateRelativePath(string root, string fullPath, out string relativePath)
        => StoragePathContainment.TryCreateRelativePath(root, fullPath, out relativePath);

    public static string ResolveFullPath(string root, string relativePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);
        return TryResolveContainedPath(root, relativePath, out var fullPath)
            ? fullPath
            : throw new ArgumentException($"Generated image path '{relativePath}' escapes root '{root}'.", nameof(relativePath));
    }
}
