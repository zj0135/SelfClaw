using SelfClaw.Core.Models;

namespace SelfClaw.Core.Storage;

/// <summary>
/// Single source of truth for the attachment storage layout, limits, media types and containment rules:
/// the writer, the queue, the bridge and the cleanup paths must agree on them, or files land where
/// nothing can read them.
/// </summary>
public static class AttachmentPathRules
{
    /// <summary>The one authoritative single-image ceiling: the store, the bridge and the queue all read it.</summary>
    public const int MaximumByteLength = 10 * 1024 * 1024;

    public const string PngMediaType = "image/png";
    public const string JpegMediaType = "image/jpeg";
    public const string GifMediaType = "image/gif";
    public const string WebpMediaType = "image/webp";

    /// <summary>The media types a submission may carry; anything else is refused before a byte is stored.</summary>
    public static readonly IReadOnlySet<string> AllowedMediaTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        PngMediaType,
        JpegMediaType,
        GifMediaType,
        WebpMediaType
    };

    private const string AttachmentsDirectoryName = "attachments";

    private static readonly IReadOnlyDictionary<string, string> ExtensionByMediaType =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [PngMediaType] = ".png",
            [JpegMediaType] = ".jpg",
            [GifMediaType] = ".gif",
            [WebpMediaType] = ".webp"
        };

    private static readonly IReadOnlyDictionary<string, string> MediaTypeByExtension =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [".png"] = PngMediaType,
            [".jpg"] = JpegMediaType,
            [".jpeg"] = JpegMediaType,
            [".gif"] = GifMediaType,
            [".webp"] = WebpMediaType
        };

    public static string ResolveRoot(string appDataDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(appDataDirectory);
        return Path.Combine(appDataDirectory, AttachmentsDirectoryName);
    }

    public static string ResolveConversationDirectory(string root, Guid conversationId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        return Path.Combine(root, conversationId.ToString("D"));
    }

    public static bool TryResolveContainedPath(string root, string relativePath, out string fullPath)
        => StoragePathContainment.TryResolveContainedPath(root, relativePath, out fullPath);

    public static bool TryResolveExistingFile(string root, string relativePath, out string fullPath)
        => StoragePathContainment.TryResolveExistingFile(root, relativePath, out fullPath);

    /// <summary>
    /// Maps an absolute storage path back to a root-relative path. The queue persists only this form, so a
    /// stored reference can never point outside the attachment root.
    /// </summary>
    public static bool TryCreateRelativePath(string root, string fullPath, out string relativePath)
        => StoragePathContainment.TryCreateRelativePath(root, fullPath, out relativePath);

    /// <summary>
    /// Resolves a persisted absolute storage path to a file inside the attachment root. The queue stores
    /// relative references but messages store absolute paths, so both forms must share one containment rule.
    /// </summary>
    public static bool TryResolveStoredFile(string root, string storagePath, out string fullPath)
    {
        fullPath = string.Empty;
        return TryCreateRelativePath(root, storagePath, out var relativePath)
            && TryResolveExistingFile(root, relativePath, out fullPath);
    }

    /// <summary>
    /// Validates that a stored attachment path belongs to the attachment root and still exists on disk,
    /// returning its root-relative path for <see cref="Interfaces.IMediaAssetUriResolver"/>.
    /// </summary>
    public static bool TryResolveExistingRelativePath(string root, string storagePath, out string relativePath)
    {
        if (TryCreateRelativePath(root, storagePath, out var candidate)
            && TryResolveExistingFile(root, candidate, out _))
        {
            relativePath = candidate;
            return true;
        }

        relativePath = string.Empty;
        return false;
    }

    /// <summary>
    /// Derives the on-disk location from a reference alone, so the sender never gets to name a path.
    /// </summary>
    public static string CreateRelativePath(Guid conversationId, Guid attachmentId, string mediaType)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mediaType);
        if (conversationId == Guid.Empty || attachmentId == Guid.Empty)
        {
            throw new ArgumentException("An attachment reference requires non-empty identifiers.", nameof(conversationId));
        }

        return TryResolveExtension(mediaType, out var extension)
            ? Path.Combine(conversationId.ToString("D"), attachmentId.ToString("D") + extension)
            : throw new ArgumentException($"Unsupported attachment media type '{mediaType}'.", nameof(mediaType));
    }

    /// <summary>
    /// Builds the persisted row for a stored reference. Containment, existence and the skip policy
    /// stay with the caller; only the record shape is shared, so the queue, the boundary and the
    /// test doubles cannot drift apart.
    /// </summary>
    public static MessageAttachmentRecord CreateRecord(AttachmentReference reference, string fullPath,
        Guid messageId, DateTimeOffset createdAtUtc)
    {
        ArgumentNullException.ThrowIfNull(reference);
        ArgumentException.ThrowIfNullOrWhiteSpace(fullPath);
        return new MessageAttachmentRecord(reference.AttachmentId, messageId, MessageAttachmentKind.Image,
            reference.FileName, reference.MediaType, fullPath, reference.ByteLength, createdAtUtc);
    }

    public static bool TryResolveExtension(string mediaType, out string extension)
        => ExtensionByMediaType.TryGetValue(mediaType?.Trim() ?? string.Empty, out extension!);

    public static bool TryResolveMediaType(string fileName, out string mediaType)
        => MediaTypeByExtension.TryGetValue(Path.GetExtension(fileName ?? string.Empty), out mediaType!);
}
