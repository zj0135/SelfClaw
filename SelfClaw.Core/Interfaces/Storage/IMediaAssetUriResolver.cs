namespace SelfClaw.Core.Interfaces;

/// <summary>
/// Resolves relative attachment and generated-image storage paths into shell-loadable URIs,
/// isolating projection and workbench services from WebView virtual-host or local-file URI schemes.
/// </summary>
public interface IMediaAssetUriResolver
{
    Uri ResolveAttachmentUri(string relativePath);

    Uri ResolveGeneratedImageUri(string relativePath);
}
