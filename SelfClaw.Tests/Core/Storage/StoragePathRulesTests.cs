using FluentAssertions;
using SelfClaw.Core.Storage;

namespace SelfClaw.Tests.Core.Storage;

public sealed class StoragePathRulesTests : IDisposable
{
    private readonly string _rootPath;

    public StoragePathRulesTests()
    {
        _rootPath = Path.Combine(Path.GetTempPath(), "SelfClawTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_rootPath);
    }

    [Fact]
    public void AttachmentPathRules_resolves_layout_and_containment()
    {
        var attachmentsRoot = AttachmentPathRules.ResolveRoot(_rootPath);
        var conversationId = Guid.NewGuid();
        var attachmentId = Guid.NewGuid();
        var relativePath = AttachmentPathRules.CreateRelativePath(conversationId, attachmentId, AttachmentPathRules.PngMediaType);
        var directory = AttachmentPathRules.ResolveConversationDirectory(attachmentsRoot, conversationId);
        Directory.CreateDirectory(directory);
        var expectedPath = Path.Combine(attachmentsRoot, relativePath);
        File.WriteAllBytes(expectedPath, [1, 2, 3]);

        AttachmentPathRules.TryResolveExistingFile(attachmentsRoot, relativePath, out var resolved)
            .Should().BeTrue();
        resolved.Should().Be(Path.GetFullPath(expectedPath));

        AttachmentPathRules.TryCreateRelativePath(attachmentsRoot, expectedPath, out var roundTripped)
            .Should().BeTrue();
        roundTripped.Should().Be(relativePath);

        AttachmentPathRules.TryResolveStoredFile(attachmentsRoot, expectedPath, out var stored)
            .Should().BeTrue();
        stored.Should().Be(Path.GetFullPath(expectedPath));
    }

    [Theory]
    [InlineData("../escape.png")]
    [InlineData("..\\escape.png")]
    [InlineData(".")]
    [InlineData("sub/../../escape.png")]
    public void AttachmentPathRules_rejects_escaping_paths(string relativePath)
    {
        var attachmentsRoot = AttachmentPathRules.ResolveRoot(_rootPath);

        AttachmentPathRules.TryResolveContainedPath(attachmentsRoot, relativePath, out var resolved)
            .Should().BeFalse();
        resolved.Should().BeEmpty();
    }

    [Fact]
    public void GeneratedImagePathRules_resolves_day_bucket_and_rejects_escape()
    {
        var imagesRoot = GeneratedImagePathRules.ResolveRoot(_rootPath);
        var id = Guid.Parse("11111111-2222-3333-4444-555555555555");
        var createdAtUtc = new DateTimeOffset(2026, 12, 13, 10, 0, 0, TimeSpan.Zero);

        var relativePath = GeneratedImagePathRules.CreateRelativePath(createdAtUtc, id, ".png");
        relativePath.Should().Be(Path.Combine("20261213", $"{id:N}.png"));

        var fullPath = GeneratedImagePathRules.ResolveFullPath(imagesRoot, relativePath);
        fullPath.Should().Be(Path.GetFullPath(Path.Combine(imagesRoot, relativePath)));

        var escaping = () => GeneratedImagePathRules.ResolveFullPath(imagesRoot, "../outside.png");
        escaping.Should().Throw<ArgumentException>();

        GeneratedImagePathRules.TryResolveContainedPath(imagesRoot, ".", out _).Should().BeFalse();
        GeneratedImagePathRules.TryResolveContainedPath(imagesRoot, Path.Combine(_rootPath, "outside.png"), out _).Should().BeFalse();
    }

    public void Dispose()
    {
        if (Directory.Exists(_rootPath))
        {
            Directory.Delete(_rootPath, recursive: true);
        }
    }
}
