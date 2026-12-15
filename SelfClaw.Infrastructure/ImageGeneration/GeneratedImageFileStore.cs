using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SelfClaw.Core.Interfaces;
using SelfClaw.Core.Models;
using SelfClaw.Core.Options;
using SelfClaw.Core.Storage;

namespace SelfClaw.Infrastructure.ImageGeneration;

/// <summary>
/// Persists generated image bytes under the day-bucketed generated-images directory, determines file
/// extensions from magic bytes so asset servers emit the right media type, and prunes folders older
/// than the 7-day retention window.
/// </summary>
public sealed class GeneratedImageFileStore : IGeneratedImageStore
{
    private const int RetentionDays = 7;

    private readonly StoragePaths _storagePaths;
    private readonly ILogger<GeneratedImageFileStore> _logger;

    public GeneratedImageFileStore(
        StoragePaths storagePaths,
        ILogger<GeneratedImageFileStore>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(storagePaths);
        _storagePaths = storagePaths;
        _logger = logger ?? NullLogger<GeneratedImageFileStore>.Instance;
    }

    public async Task<StoredGeneratedImage> SaveAsync(
        ReadOnlyMemory<byte> imageBytes,
        DateTimeOffset createdAtUtc,
        CancellationToken cancellationToken = default)
    {
        if (imageBytes.IsEmpty)
        {
            throw new ArgumentException("Generated image bytes cannot be empty.", nameof(imageBytes));
        }

        var root = GeneratedImagePathRules.ResolveRoot(_storagePaths.AppDataDirectory);
        var id = Guid.NewGuid();
        var relativePath = GeneratedImagePathRules.CreateRelativePath(
            createdAtUtc,
            id,
            DetectExtension(imageBytes.Span));
        var fullPath = GeneratedImagePathRules.ResolveFullPath(root, relativePath);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        await File.WriteAllBytesAsync(fullPath, imageBytes, cancellationToken).ConfigureAwait(false);
        return new StoredGeneratedImage(id, relativePath);
    }

    public void PruneExpired(DateTimeOffset nowUtc)
    {
        var root = GeneratedImagePathRules.ResolveRoot(_storagePaths.AppDataDirectory);
        try
        {
            if (!Directory.Exists(root))
            {
                return;
            }

            var cutoff = nowUtc.UtcDateTime.Date.AddDays(-RetentionDays);
            foreach (var directory in Directory.EnumerateDirectories(root))
            {
                var name = Path.GetFileName(directory);
                if (!DateTime.TryParseExact(
                        name,
                        GeneratedImagePathRules.DayBucketFormat,
                        CultureInfo.InvariantCulture,
                        DateTimeStyles.None,
                        out var day)
                    || day >= cutoff)
                {
                    continue;
                }

                Directory.Delete(directory, recursive: true);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Retention is housekeeping: a locked file must never fail the render that triggered it.
            _logger.LogWarning(exception, "Failed to prune generated images under '{Root}'.", root);
        }
    }

    /// <summary>
    /// Gateways answer with whichever format the model produces, so the extension has to come from the
    /// bytes: labelling a JPEG as <c>.png</c> makes asset servers emit the wrong media type.
    /// </summary>
    internal static string DetectExtension(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length >= 8
            && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47)
        {
            return ".png";
        }

        if (bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
        {
            return ".jpg";
        }

        if (bytes.Length >= 12
            && bytes[0] == 0x52 && bytes[1] == 0x49 && bytes[2] == 0x46 && bytes[3] == 0x46
            && bytes[8] == 0x57 && bytes[9] == 0x45 && bytes[10] == 0x42 && bytes[11] == 0x50)
        {
            return ".webp";
        }

        return ".png";
    }
}
