using System.Text.Json;
using SelfClaw.Application.Attachments;
using SelfClaw.Core.Interfaces;
using SelfClaw.Core.Models;
using SelfClaw.Core.Storage;
using SelfClaw.Desktop.Services.WebView;

namespace SelfClaw.Desktop.Services.Attachments;

/// <summary>
/// Thin WebView protocol proxy mapping <c>attachments/*</c> messages onto
/// <see cref="AttachmentAppService"/> and translating stored records into preview URLs.
/// </summary>
internal sealed class AttachmentBridge
{
    private const string ResultType = "attachments/result";
    private const string OperationPrefix = "attachments/";

    private readonly AttachmentAppService _attachmentService;
    private readonly IMediaAssetUriResolver _assetUriResolver;
    private readonly WebViewHostChannel _channel;
    private readonly IUiDispatcher _dispatcher;

    public AttachmentBridge(
        AttachmentAppService attachmentService,
        IMediaAssetUriResolver assetUriResolver,
        WebViewHostChannel channel,
        IUiDispatcher dispatcher)
    {
        ArgumentNullException.ThrowIfNull(attachmentService);
        ArgumentNullException.ThrowIfNull(assetUriResolver);
        ArgumentNullException.ThrowIfNull(channel);
        ArgumentNullException.ThrowIfNull(dispatcher);
        _attachmentService = attachmentService;
        _assetUriResolver = assetUriResolver;
        _channel = channel;
        _dispatcher = dispatcher;
    }

    internal string AttachmentsRoot => _attachmentService.AttachmentsRoot;

    internal async Task HandleAsync(
        string type,
        JsonElement payload,
        nint ownerHandle,
        CancellationToken cancellationToken)
    {
        var requestId = ReadOptionalString(payload, "requestId");
        var operation = type.StartsWith(OperationPrefix, StringComparison.Ordinal)
            ? type[OperationPrefix.Length..]
            : type;
        try
        {
            IReadOnlyList<object> attachments;
            switch (operation)
            {
                case "pick":
                {
                    var records = await _attachmentService
                        .PickAndIngestAsync(
                            ReadGuid(payload, "conversationId"),
                            ownerHandle,
                            ReadBoolean(payload, "multiple", fallback: true),
                            cancellationToken)
                        .ConfigureAwait(false);
                    attachments = records.Select(ToResponse).ToArray();
                    break;
                }
                case "ingest-bytes":
                {
                    var record = await _attachmentService
                        .IngestBase64Async(
                            ReadGuid(payload, "conversationId"),
                            ReadOptionalString(payload, "fileName") ?? string.Empty,
                            ReadOptionalString(payload, "mediaType") ?? string.Empty,
                            ReadOptionalString(payload, "dataBase64"),
                            cancellationToken)
                        .ConfigureAwait(false);
                    attachments = [ToResponse(record)];
                    break;
                }
                case "discard":
                    await _attachmentService
                        .DiscardAsync(
                            ReadGuid(payload, "conversationId"),
                            ReadGuid(payload, "attachmentId"),
                            cancellationToken)
                        .ConfigureAwait(false);
                    attachments = [];
                    break;
                default:
                    throw new ArgumentException($"不支持的附件操作「{type}」。");
            }

            await ReplyAsync(new { type = ResultType, requestId, operation, ok = true, attachments }).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            await ReplyAsync(new { type = ResultType, requestId, operation, ok = false, error = exception.Message })
                .ConfigureAwait(false);
        }
    }

    private object ToResponse(MessageAttachmentRecord record)
    {
        var previewUrl = AttachmentPathRules.TryResolveExistingRelativePath(
                _attachmentService.AttachmentsRoot,
                record.StoragePath,
                out var relativePath)
            ? _assetUriResolver.ResolveAttachmentUri(relativePath).AbsoluteUri
            : null;
        return new
        {
            attachmentId = record.Id.ToString("D"),
            fileName = record.FileName,
            mediaType = record.MediaType,
            byteLength = record.ByteLength,
            previewUrl
        };
    }

    private Task ReplyAsync(object response)
    {
        if (_dispatcher.CheckAccess())
        {
            _channel.PostResponse(response);
            return Task.CompletedTask;
        }

        return _dispatcher.InvokeAsync(() => _channel.PostResponse(response));
    }

    private static string? ReadOptionalString(JsonElement payload, string propertyName)
    {
        if (!payload.TryGetProperty(propertyName, out var element) || element.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        var value = element.GetString();
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    private static Guid ReadGuid(JsonElement payload, string propertyName)
        => Guid.TryParse(ReadOptionalString(payload, propertyName), out var value) && value != Guid.Empty
            ? value
            : throw new ArgumentException($"{propertyName} 必须是有效的标识。");

    private static bool ReadBoolean(JsonElement payload, string propertyName, bool fallback)
        => payload.TryGetProperty(propertyName, out var element) && element.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? element.GetBoolean()
            : fallback;
}
