using FluentAssertions;
using SelfClaw.Core.Options;
using SelfClaw.Core.Storage;

namespace SelfClaw.Tests.Core.Storage;

public sealed class MediaAssetUriResolverTests
{
    [Fact]
    public void LocalFileAssetUriResolver_maps_relative_paths_to_file_uris_and_rejects_escapes()
    {
        var root = Path.Combine(Path.GetTempPath(), "SelfClawTests", Guid.NewGuid().ToString("N"));
        var paths = StoragePathDefaults.Create(root, Path.Combine(root, "selfclaw.db"), Path.Combine(root, "secrets"));
        var resolver = new LocalFileAssetUriResolver(paths);

        var attachmentUri = resolver.ResolveAttachmentUri("conv-1/image 1.png");
        attachmentUri.IsFile.Should().BeTrue();
        attachmentUri.LocalPath.Should().Be(Path.Combine(AttachmentPathRules.ResolveRoot(root), "conv-1", "image 1.png"));

        var generatedUri = resolver.ResolveGeneratedImageUri("20261217/render.png");
        generatedUri.IsFile.Should().BeTrue();
        generatedUri.LocalPath.Should().Be(Path.Combine(GeneratedImagePathRules.ResolveRoot(root), "20261217", "render.png"));

        var escapeAttachment = () => resolver.ResolveAttachmentUri("../secrets/key.txt");
        escapeAttachment.Should().Throw<ArgumentException>();

        var escapeGenerated = () => resolver.ResolveGeneratedImageUri("../attachments/a.png");
        escapeGenerated.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void LocalFileAssetUriResolver_preserves_hash_and_percent_characters_in_root_path()
    {
        var root = Path.Combine(Path.GetTempPath(), "SelfClawTests", $"C#Dev%20-{Guid.NewGuid():N}");
        var paths = StoragePathDefaults.Create(root, Path.Combine(root, "selfclaw.db"), Path.Combine(root, "secrets"));
        var resolver = new LocalFileAssetUriResolver(paths);

        var attachmentUri = resolver.ResolveAttachmentUri("conv-1/file#1%20.png");
        attachmentUri.IsFile.Should().BeTrue();
        attachmentUri.Fragment.Should().BeEmpty();
        attachmentUri.LocalPath.Should().Be(Path.Combine(AttachmentPathRules.ResolveRoot(root), "conv-1", "file#1%20.png"));

        var generatedUri = resolver.ResolveGeneratedImageUri("20261218/gen.png");
        generatedUri.IsFile.Should().BeTrue();
        generatedUri.Fragment.Should().BeEmpty();
        generatedUri.LocalPath.Should().Be(Path.Combine(GeneratedImagePathRules.ResolveRoot(root), "20261218", "gen.png"));
    }
}
