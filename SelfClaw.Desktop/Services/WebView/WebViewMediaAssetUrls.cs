using System.IO;
using SelfClaw.Core.Storage;

namespace SelfClaw.Desktop.Services.WebView;

/// <summary>
/// WebView2 virtual-host URL builder for stored attachments and generated images.
/// Stays in the WebView shell until Phase 5a introduces <c>IMediaAssetUriResolver</c>.
/// </summary>
internal static class WebViewMediaAssetUrls
{
    internal const string AttachmentHostName = "attachments.selfclaw.local";
    internal const string GeneratedImageHostName = "generated-images.selfclaw.local";

    internal static string CreateAttachmentSourceUrl(string relativePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);
        var normalizedPath = relativePath
            .Replace(Path.DirectorySeparatorChar, '/')
            .Replace(Path.AltDirectorySeparatorChar, '/');
        return $"https://{AttachmentHostName}/{Uri.EscapeDataString(normalizedPath).Replace("%2F", "/", StringComparison.OrdinalIgnoreCase)}";
    }

    internal static bool TryCreateAttachmentSourceUrl(string root, string fullPath, out string? sourceUrl)
    {
        sourceUrl = null;
        if (!AttachmentPathRules.TryCreateRelativePath(root, fullPath, out var relativePath)
            || !AttachmentPathRules.TryResolveExistingFile(root, relativePath, out _))
        {
            return false;
        }

        sourceUrl = CreateAttachmentSourceUrl(relativePath);
        return true;
    }

    internal static string CreateGeneratedImageSourceUrl(string relativePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);
        var normalized = relativePath
            .Replace(Path.DirectorySeparatorChar, '/')
            .Replace(Path.AltDirectorySeparatorChar, '/');
        return $"https://{GeneratedImageHostName}/{normalized}";
    }
}
