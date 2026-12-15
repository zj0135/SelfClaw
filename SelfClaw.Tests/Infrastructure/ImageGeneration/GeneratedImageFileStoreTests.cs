using FluentAssertions;
using SelfClaw.Core.Options;
using SelfClaw.Core.Storage;
using SelfClaw.Infrastructure.ImageGeneration;

namespace SelfClaw.Tests.Infrastructure.ImageGeneration;

public sealed class GeneratedImageFileStoreTests : IDisposable
{
    private readonly string _rootPath = Path.Combine(
        Path.GetTempPath(),
        "SelfClawTests",
        Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task SaveAsync_writes_bytes_with_magic_detected_extension_in_day_bucket()
    {
        var store = CreateStore();
        var createdAt = new DateTimeOffset(2026, 12, 14, 10, 0, 0, TimeSpan.Zero);

        var png = await store.SaveAsync(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, createdAt);
        var jpeg = await store.SaveAsync(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }, createdAt);
        var webp = await store.SaveAsync(
            new byte[] { 0x52, 0x49, 0x46, 0x46, 0x00, 0x00, 0x00, 0x00, 0x57, 0x45, 0x42, 0x50 },
            createdAt);
        var unknown = await store.SaveAsync(new byte[] { 0x01, 0x02, 0x03 }, createdAt);

        png.RelativePath.Should().StartWith("20261214").And.EndWith(".png");
        jpeg.RelativePath.Should().StartWith("20261214").And.EndWith(".jpg");
        webp.RelativePath.Should().StartWith("20261214").And.EndWith(".webp");
        unknown.RelativePath.Should().StartWith("20261214").And.EndWith(".png");

        var imagesRoot = GeneratedImagePathRules.ResolveRoot(_rootPath);
        File.Exists(GeneratedImagePathRules.ResolveFullPath(imagesRoot, png.RelativePath)).Should().BeTrue();
        File.Exists(GeneratedImagePathRules.ResolveFullPath(imagesRoot, jpeg.RelativePath)).Should().BeTrue();
        File.Exists(GeneratedImagePathRules.ResolveFullPath(imagesRoot, webp.RelativePath)).Should().BeTrue();
    }

    [Fact]
    public void PruneExpired_deletes_only_day_buckets_older_than_seven_days()
    {
        var store = CreateStore();
        var imagesRoot = GeneratedImagePathRules.ResolveRoot(_rootPath);
        var expiredDir = Path.Combine(imagesRoot, "20261206");
        var cutoffBoundaryDir = Path.Combine(imagesRoot, "20261207");
        var recentDir = Path.Combine(imagesRoot, "20261214");
        var nonBucketDir = Path.Combine(imagesRoot, "notes");
        foreach (var dir in new[] { expiredDir, cutoffBoundaryDir, recentDir, nonBucketDir })
        {
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "marker.txt"), "x");
        }

        store.PruneExpired(new DateTimeOffset(2026, 12, 14, 18, 0, 0, TimeSpan.Zero));

        Directory.Exists(expiredDir).Should().BeFalse();
        Directory.Exists(cutoffBoundaryDir).Should().BeTrue();
        Directory.Exists(recentDir).Should().BeTrue();
        Directory.Exists(nonBucketDir).Should().BeTrue();
    }

    public void Dispose()
    {
        if (Directory.Exists(_rootPath))
        {
            Directory.Delete(_rootPath, recursive: true);
        }
    }

    private GeneratedImageFileStore CreateStore()
        => new(StoragePathDefaults.Create(
            _rootPath,
            Path.Combine(_rootPath, "selfclaw.db"),
            Path.Combine(_rootPath, "secrets")));
}
