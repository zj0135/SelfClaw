using SelfClaw.Core.Interfaces;
using SelfClaw.Core.Options;

namespace SelfClaw.Core.Storage;

/// <summary>
/// Cross-shell <see cref="IMediaAssetUriResolver"/> mapping relative attachment and generated-image
/// storage paths to <c>file:///</c> URIs rooted under <see cref="StoragePaths.AppDataDirectory"/>.
/// </summary>
public sealed class LocalFileAssetUriResolver : IMediaAssetUriResolver
{
    private readonly string _attachmentsRoot;
    private readonly string _generatedImagesRoot;

    public LocalFileAssetUriResolver(StoragePaths storagePaths)
    {
        ArgumentNullException.ThrowIfNull(storagePaths);
        _attachmentsRoot = AttachmentPathRules.ResolveRoot(storagePaths.AppDataDirectory);
        _generatedImagesRoot = GeneratedImagePathRules.ResolveRoot(storagePaths.AppDataDirectory);
    }

    public Uri ResolveAttachmentUri(string relativePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);
        if (!AttachmentPathRules.TryResolveContainedPath(_attachmentsRoot, relativePath, out var fullPath))
        {
            throw new ArgumentException(
                $"Attachment path '{relativePath}' escapes root '{_attachmentsRoot}'.",
                nameof(relativePath));
        }

        return CreateFileUri(fullPath);
    }

    public Uri ResolveGeneratedImageUri(string relativePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);
        var fullPath = GeneratedImagePathRules.ResolveFullPath(_generatedImagesRoot, relativePath);
        return CreateFileUri(fullPath);
    }

    private static Uri CreateFileUri(string fullPath)
    {
        // Passing a raw Windows path to new Uri(string) treats '#' as a URI fragment and misinterprets '%xx'.
        var normalized = Path.GetFullPath(fullPath).Replace('\\', '/');
        var segments = normalized.Split('/');
        for (var index = 0; index < segments.Length; index++)
        {
            var segment = segments[index];
            if (index == 0 && segment.Length == 2 && char.IsAsciiLetter(segment[0]) && segment[1] == ':')
            {
                continue;
            }

            segments[index] = Uri.EscapeDataString(segment);
        }

        var prefix = normalized.StartsWith("//", StringComparison.Ordinal)
            ? "file:"
            : normalized.StartsWith('/')
                ? "file://"
                : "file:///";
        return new Uri(prefix + string.Join('/', segments), UriKind.Absolute);
    }
}
