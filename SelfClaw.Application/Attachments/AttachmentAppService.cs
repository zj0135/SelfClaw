using SelfClaw.Core.Interfaces;
using SelfClaw.Core.Models;
using SelfClaw.Core.Options;
using SelfClaw.Core.Storage;

namespace SelfClaw.Application.Attachments;

/// <summary>
/// 应用层附件用例服务：承接图片选择入库、base64 大小限制与解码校验、以及未发送附件的丢弃，
/// 隔离 UI 壳（WebView Bridge 或原生 XAML）与底层存储规则。
/// </summary>
public sealed class AttachmentAppService
{
    private const int MaximumFileNameLength = 260;
    private const int MaximumMediaTypeLength = 64;
    // Base64 spends four characters per three bytes; the ceiling is checked before decoding so an
    // oversized paste is refused before its decoded buffer is allocated.
    private const int MaximumBase64Length = (AttachmentPathRules.MaximumByteLength + 2) / 3 * 4;

    private readonly IAttachmentStore _attachments;
    private readonly IFileDialogService _fileDialogs;
    private readonly string _attachmentsRoot;

    public AttachmentAppService(
        IAttachmentStore attachments,
        IFileDialogService fileDialogs,
        StoragePaths storagePaths)
    {
        ArgumentNullException.ThrowIfNull(attachments);
        ArgumentNullException.ThrowIfNull(fileDialogs);
        ArgumentNullException.ThrowIfNull(storagePaths);
        _attachments = attachments;
        _fileDialogs = fileDialogs;
        _attachmentsRoot = AttachmentPathRules.ResolveRoot(storagePaths.AppDataDirectory);
    }

    /// <summary>
    /// The root the store writes under, already resolved once: callers validate queued references
    /// against it instead of resolving a second copy of the layout.
    /// </summary>
    public string AttachmentsRoot => _attachmentsRoot;

    public async Task<IReadOnlyList<MessageAttachmentRecord>> PickAndIngestAsync(
        Guid conversationId,
        nint ownerHandle,
        bool allowMultiple = true,
        CancellationToken cancellationToken = default)
    {
        EnsureValidId(conversationId, nameof(conversationId));
        var paths = await _fileDialogs
            .PickImageFilesAsync(ownerHandle, ResolvePickerDirectory(), allowMultiple, cancellationToken)
            .ConfigureAwait(false);
        if (!allowMultiple && paths.Count > 1)
        {
            paths = [paths[0]];
        }

        var records = new List<MessageAttachmentRecord>(paths.Count);
        foreach (var path in paths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            records.Add(await IngestFileAsync(conversationId, path, cancellationToken).ConfigureAwait(false));
        }

        return records;
    }

    public async Task<MessageAttachmentRecord> IngestFileAsync(
        Guid conversationId,
        string path,
        CancellationToken cancellationToken = default)
    {
        EnsureValidId(conversationId, nameof(conversationId));
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var fileName = Path.GetFileName(path);
        var mediaType = ResolveMediaType(fileName);
        try
        {
            await using var content = File.OpenRead(path);
            return await _attachments
                .IngestAsync(conversationId, content, fileName, mediaType, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (ArgumentException exception)
        {
            // Store-side rejections (whitelist, magic bytes, size) share one readable line; the user only
            // needs to know the file was not added.
            throw new ArgumentException($"无法添加图片「{fileName}」：格式不受支持或超过 10 MB 上限。", exception);
        }
    }

    public async Task<MessageAttachmentRecord> IngestBase64Async(
        Guid conversationId,
        string fileName,
        string mediaType,
        string? dataBase64,
        CancellationToken cancellationToken = default)
    {
        EnsureValidId(conversationId, nameof(conversationId));
        var validatedFileName = RequireBoundedString(fileName, nameof(fileName), MaximumFileNameLength);
        var validatedMediaType = RequireBoundedString(mediaType, nameof(mediaType), MaximumMediaTypeLength);
        if (string.IsNullOrWhiteSpace(dataBase64))
        {
            throw new ArgumentException("缺少图片数据，请重新添加。", nameof(dataBase64));
        }

        if (dataBase64.Length > MaximumBase64Length)
        {
            throw new ArgumentException($"单张图片不能超过 {AttachmentPathRules.MaximumByteLength / (1024 * 1024)} MB。", nameof(dataBase64));
        }

        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(dataBase64);
        }
        catch (FormatException exception)
        {
            throw new ArgumentException("图片数据无效，请重新添加。", exception);
        }

        try
        {
            using var content = new MemoryStream(bytes);
            return await _attachments
                .IngestAsync(conversationId, content, validatedFileName, validatedMediaType, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (ArgumentException exception)
        {
            throw new ArgumentException($"无法添加图片「{validatedFileName}」：格式不受支持或超过 10 MB 上限。", exception);
        }
    }

    public Task DiscardAsync(
        Guid conversationId,
        Guid attachmentId,
        CancellationToken cancellationToken = default)
    {
        EnsureValidId(conversationId, nameof(conversationId));
        EnsureValidId(attachmentId, nameof(attachmentId));
        return _attachments.DeleteAsync(conversationId, attachmentId, cancellationToken);
    }

    /// <summary>
    /// Validates queued attachment references and resolves each to its stored file under
    /// <see cref="AttachmentsRoot"/> so shells never parse or construct storage paths.
    /// </summary>
    public (IReadOnlyList<MessageAttachmentRecord>? Records, string? RejectionReason) ResolveQueuedAttachments(
        Guid? conversationId,
        IReadOnlyList<QueuedAttachmentReference>? references)
    {
        if (references is null || references.Count == 0)
        {
            return (null, null);
        }

        if (conversationId is not { } target || target == Guid.Empty)
        {
            return (null, ConversationInputReason.AttachmentInvalid);
        }

        var records = new List<MessageAttachmentRecord>(references.Count);
        foreach (var reference in references)
        {
            if (ResolveQueuedAttachment(target, reference) is not { } record)
            {
                return (null, ConversationInputReason.AttachmentInvalid);
            }

            records.Add(record);
        }

        return (records, null);
    }

    private MessageAttachmentRecord? ResolveQueuedAttachment(
        Guid conversationId,
        QueuedAttachmentReference reference)
    {
        if (reference.AttachmentId == Guid.Empty
            || string.IsNullOrWhiteSpace(reference.FileName)
            || reference.FileName.Length > MaximumFileNameLength
            || string.IsNullOrWhiteSpace(reference.MediaType)
            || reference.ByteLength is <= 0 or > AttachmentPathRules.MaximumByteLength)
        {
            return null;
        }

        var normalizedMediaType = reference.MediaType.Trim().ToLowerInvariant();
        if (!AttachmentPathRules.AllowedMediaTypes.Contains(normalizedMediaType))
        {
            return null;
        }

        var relativePath = AttachmentPathRules.CreateRelativePath(conversationId, reference.AttachmentId, normalizedMediaType);
        return AttachmentPathRules.TryResolveExistingFile(_attachmentsRoot, relativePath, out var fullPath)
            ? new MessageAttachmentRecord(
                reference.AttachmentId,
                Guid.Empty,
                MessageAttachmentKind.Image,
                reference.FileName,
                normalizedMediaType,
                fullPath,
                reference.ByteLength,
                DateTimeOffset.UtcNow)
            : null;
    }

    private static void EnsureValidId(Guid value, string parameterName)
    {
        if (value == Guid.Empty)
        {
            throw new ArgumentException($"{parameterName} 必须是有效的标识。", parameterName);
        }
    }

    private static string RequireBoundedString(string? value, string parameterName, int maximumLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException($"缺少 {parameterName}。", parameterName);
        }

        return value.Length <= maximumLength
            ? value
            : throw new ArgumentException($"{parameterName} 过长。", parameterName);
    }

    private static string ResolveMediaType(string fileName)
        => AttachmentPathRules.TryResolveMediaType(fileName, out var mediaType)
            ? mediaType
            : throw new ArgumentException("图片格式不受支持：只能添加 PNG、JPEG、WebP 或 GIF 图片。");

    private static string ResolvePickerDirectory()
    {
        var pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        return !string.IsNullOrWhiteSpace(pictures) && Directory.Exists(pictures)
            ? pictures
            : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    }
}
