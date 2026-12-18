using System.IO;
using SelfClaw.Core.Interfaces;

namespace SelfClaw.Desktop.WebView;

/// <summary>
/// WebView2 virtual-host <see cref="IMediaAssetUriResolver"/> mapping stored attachment and
/// generated-image relative paths to <c>https://*.selfclaw.local</c> URLs.
/// </summary>
internal sealed class WebViewVirtualHostAssetResolver : IMediaAssetUriResolver
{
    internal const string AttachmentHostName = "attachments.selfclaw.local";
    internal const string GeneratedImageHostName = "generated-images.selfclaw.local";

    private static readonly char[] InvalidSegmentChars = Path.GetInvalidFileNameChars();

    public Uri ResolveAttachmentUri(string relativePath)
        => BuildVirtualHostUri(AttachmentHostName, relativePath);

    public Uri ResolveGeneratedImageUri(string relativePath)
        => BuildVirtualHostUri(GeneratedImageHostName, relativePath);

    private static Uri BuildVirtualHostUri(string hostName, string relativePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);
        if (Path.IsPathRooted(relativePath))
        {
            throw new ArgumentException($"Media asset path '{relativePath}' must be relative.", nameof(relativePath));
        }

        var normalized = relativePath
            .Replace(Path.DirectorySeparatorChar, '/')
            .Replace(Path.AltDirectorySeparatorChar, '/');
        var segments = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0 ||
            segments.Any(segment => segment is "." or ".." || segment.IndexOfAny(InvalidSegmentChars) >= 0))
        {
            throw new ArgumentException(
                $"Media asset path '{relativePath}' contains invalid traversal segments.",
                nameof(relativePath));
        }

        var escaped = string.Join('/', segments.Select(Uri.EscapeDataString));
        return new Uri($"https://{hostName}/{escaped}", UriKind.Absolute);
    }
}
