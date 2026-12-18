using FluentAssertions;
using SelfClaw.Desktop.WebView;

namespace SelfClaw.Tests.Desktop.WebView;

public sealed class WebViewVirtualHostAssetResolverTests
{
    [Fact]
    public void WebViewVirtualHostAssetResolver_maps_relative_paths_to_virtual_hosts_and_rejects_escapes()
    {
        var resolver = new WebViewVirtualHostAssetResolver();

        var attachmentUri = resolver.ResolveAttachmentUri("conv-1/image 1.png");
        attachmentUri.AbsoluteUri.Should().Be("https://attachments.selfclaw.local/conv-1/image%201.png");

        var generatedUri = resolver.ResolveGeneratedImageUri(@"20261217\render.png");
        generatedUri.AbsoluteUri.Should().Be("https://generated-images.selfclaw.local/20261217/render.png");

        var rooted = () => resolver.ResolveAttachmentUri(@"C:\secret.png");
        rooted.Should().Throw<ArgumentException>();

        var traversal = () => resolver.ResolveGeneratedImageUri("../secret.png");
        traversal.Should().Throw<ArgumentException>();

        var invalidSegment = () => resolver.ResolveAttachmentUri("conv-1/file:stream.png");
        invalidSegment.Should().Throw<ArgumentException>();
    }
}
