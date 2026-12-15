using FluentAssertions;
using SelfClaw.Application.Attachments;
using SelfClaw.Core.Options;
using SelfClaw.Core.Storage;
using SelfClaw.Infrastructure.Attachments;
using SelfClaw.Tests.TestDoubles;

namespace SelfClaw.Tests.Application.Attachments;

public sealed class AttachmentAppServiceTests : IDisposable
{
    private static readonly byte[] PngBytes = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x01, 0x02];

    private readonly string _rootPath;
    private readonly StoragePaths _storagePaths;
    private readonly AttachmentStore _store;
    private readonly FakeFileDialogService _fileDialogs = new();
    private readonly AttachmentAppService _service;

    public AttachmentAppServiceTests()
    {
        _rootPath = Path.Combine(Path.GetTempPath(), "SelfClawTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_rootPath);
        _storagePaths = StoragePathDefaults.Create(
            _rootPath,
            Path.Combine(_rootPath, "selfclaw.db"),
            Path.Combine(_rootPath, "secrets"));
        _store = new AttachmentStore(_storagePaths);
        _service = new AttachmentAppService(_store, _fileDialogs, _storagePaths);
    }

    [Fact]
    public async Task PickAndIngestAsync_rejects_empty_conversation_id_without_opening_dialog()
    {
        var act = () => _service.PickAndIngestAsync(Guid.Empty, ownerHandle: 12);

        await act.Should().ThrowAsync<ArgumentException>();
        _fileDialogs.ImageFileCalls.Should().Be(0);
    }

    [Fact]
    public async Task PickAndIngestAsync_enforces_single_file_cap_when_multiple_is_disabled()
    {
        _fileDialogs.ImageFiles =
        [
            CreateSourceFile("first.png", PngBytes),
            CreateSourceFile("second.png", PngBytes)
        ];

        var records = await _service.PickAndIngestAsync(Guid.NewGuid(), ownerHandle: 77, allowMultiple: false);

        records.Should().ContainSingle().Which.FileName.Should().Be("first.png");
        _fileDialogs.LastOwnerHandle.Should().Be(77);
        _fileDialogs.LastAllowMultiple.Should().BeFalse();
    }

    [Fact]
    public async Task IngestBase64Async_rejects_oversized_payload_before_decoding()
    {
        var oversized = new string('A', (14 * 1024 * 1024) + 4);

        var act = () => _service.IngestBase64Async(Guid.NewGuid(), "huge.png", "image/png", oversized);

        await act.Should().ThrowAsync<ArgumentException>().WithMessage("*10 MB*");
    }

    [Fact]
    public async Task IngestBase64Async_writes_valid_image_and_DiscardAsync_deletes_it()
    {
        var conversationId = Guid.NewGuid();
        var record = await _service.IngestBase64Async(
            conversationId,
            "clip.png",
            "image/png",
            Convert.ToBase64String(PngBytes));

        File.Exists(record.StoragePath).Should().BeTrue();
        await _service.DiscardAsync(conversationId, record.Id);
        File.Exists(record.StoragePath).Should().BeFalse();
        AttachmentPathRules.TryResolveExistingFile(_service.AttachmentsRoot, $"{conversationId:D}/{record.Id:D}.png", out _)
            .Should().BeFalse();
    }

    public void Dispose()
    {
        if (Directory.Exists(_rootPath))
        {
            Directory.Delete(_rootPath, recursive: true);
        }
    }

    private string CreateSourceFile(string fileName, byte[] bytes)
    {
        var path = Path.Combine(_rootPath, fileName);
        File.WriteAllBytes(path, bytes);
        return path;
    }
}
