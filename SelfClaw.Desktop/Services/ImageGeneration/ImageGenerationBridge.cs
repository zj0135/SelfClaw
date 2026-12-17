using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SelfClaw.Application.ImageGeneration;
using SelfClaw.Core.Models;
using SelfClaw.Desktop.Services.WebView;

namespace SelfClaw.Desktop.Services.ImageGeneration;

/// <summary>
/// Thin WebView protocol adapter mapping <c>image-generation/*</c> onto
/// <see cref="ImageGenerationWorkbenchService"/> and translating stored relative paths to
/// generated-images virtual host URLs.
/// </summary>
internal sealed class ImageGenerationBridge
{
    private readonly ImageGenerationWorkbenchService _workbench;
    private readonly ILogger<ImageGenerationBridge> _logger;

    public ImageGenerationBridge(
        ImageGenerationWorkbenchService workbench,
        ILogger<ImageGenerationBridge>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(workbench);
        _workbench = workbench;
        _logger = logger ?? NullLogger<ImageGenerationBridge>.Instance;
    }

    public async Task<object> TryHandleAsync(
        string type,
        JsonElement payload,
        CancellationToken cancellationToken = default)
    {
        string? requestId = null;
        try
        {
            requestId = ReadOptionalString(payload, "requestId", ImageGenerationWorkbenchService.MaxIdentifierLength);
            return type switch
            {
                "image-generation/list-models" => await HandleListModelsAsync(type, requestId, cancellationToken).ConfigureAwait(false),
                "image-generation/generate" => await HandleGenerateAsync(type, payload, requestId, cancellationToken).ConfigureAwait(false),
                "image-generation/edit" => await HandleEditAsync(type, payload, requestId, cancellationToken).ConfigureAwait(false),
                "image-generation/cancel" => HandleCancel(payload, type, requestId),
                _ => throw new ArgumentException($"Unsupported image generation message '{type}'.")
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Shutdown or window teardown: the request never produced an answer, and inventing a
            // failure result here would hide a real cancellation from the router.
            throw;
        }
        catch (TimeoutException)
        {
            _logger.LogWarning("Image generation timed out for request '{Type}'", type);
            return new
            {
                type,
                requestId,
                ok = false,
                error = "生图超时：服务端长时间没有返回结果。请减少生成数量、换用更快的模型，或检查网络与代理设置。"
            };
        }
        catch (ArgumentException exception)
        {
            _logger.LogWarning("Image generation request '{Type}' was rejected: {Message}", type, exception.Message);
            return new { type, requestId, ok = false, error = exception.Message };
        }
        catch (Exception exception) when (IsConfigurationFault(exception))
        {
            _logger.LogWarning("Image generation rejected by configuration: {Message}", exception.Message);
            return new { type, requestId, ok = false, error = $"生图配置有误：{exception.Message}" };
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Error handling image generation request '{Type}'", type);
            return new { type, requestId, ok = false, error = $"生图失败：{exception.Message}" };
        }
    }

    private static bool IsConfigurationFault(Exception exception) =>
        exception is InvalidOperationException or NotSupportedException or KeyNotFoundException;

    private async Task<object> HandleListModelsAsync(string type, string? requestId, CancellationToken cancellationToken)
    {
        var items = await _workbench.ListModelsAsync(cancellationToken).ConfigureAwait(false);
        var models = items.Select(ToModelWire).ToArray();
        return new { type, requestId, ok = true, models };
    }

    private async Task<object> HandleGenerateAsync(
        string type,
        JsonElement payload,
        string? requestId,
        CancellationToken cancellationToken)
    {
        var request = new ImageGenerationWorkbenchRequest(
            ReadOptionalGuid(payload, "modelProfileId", "profileId"),
            ReadOptionalRawString(payload, "jobId"),
            ReadOptionalRawString(payload, "prompt"),
            ReadOptionalInt(payload, "count"),
            ReadOptionalRawString(payload, "size"),
            ReadOptionalEnum<ImageGenerationQuality>(payload, "quality"),
            ReadOptionalEnum<ImageGenerationStyle>(payload, "style"),
            ReadOptionalEnum<ImageGenerationBackground>(payload, "background"),
            ReadOptionalEnum<ImageGenerationOutputFormat>(payload, "outputFormat"),
            ReadOptionalInt(payload, "outputCompression"),
            ReadOptionalEnum<ImageGenerationModeration>(payload, "moderation"));

        var result = await _workbench.GenerateAsync(request, cancellationToken).ConfigureAwait(false);
        return ToResultWire(type, requestId, result);
    }

    private async Task<object> HandleEditAsync(
        string type,
        JsonElement payload,
        string? requestId,
        CancellationToken cancellationToken)
    {
        var request = new ImageEditWorkbenchRequest(
            ReadOptionalGuid(payload, "modelProfileId", "profileId"),
            ReadOptionalRawString(payload, "jobId"),
            ReadOptionalRawString(payload, "imageBase64"),
            ReadOptionalRawString(payload, "prompt"),
            ReadOptionalInt(payload, "count"),
            ReadOptionalRawString(payload, "size"),
            ReadOptionalEnum<ImageGenerationQuality>(payload, "quality"),
            ReadOptionalEnum<ImageGenerationBackground>(payload, "background"),
            ReadOptionalEnum<ImageGenerationOutputFormat>(payload, "outputFormat"),
            ReadOptionalInt(payload, "outputCompression"));

        var result = await _workbench.EditAsync(request, cancellationToken).ConfigureAwait(false);
        return ToResultWire(type, requestId, result);
    }

    private object HandleCancel(JsonElement payload, string type, string? requestId)
    {
        _workbench.CancelJob(ReadOptionalRawString(payload, "jobId"));
        return new { type, requestId, ok = true };
    }

    private static object ToResultWire(string type, string? requestId, ImageGenerationWorkbenchResult result)
    {
        if (result.Cancelled)
        {
            return new { type, requestId, ok = false, cancelled = true };
        }

        var images = result.Images.Select(ToImageWire).ToArray();
        return new
        {
            type,
            requestId,
            ok = true,
            images,
            durationMs = result.Duration.TotalMilliseconds,
            modelProfileId = result.ModelProfileId
        };
    }

    private static object ToImageWire(GeneratedImageArtifact artifact)
    {
        var url = artifact.StoredRelativePath is not null
            ? WebViewMediaAssetUrls.CreateGeneratedImageSourceUrl(artifact.StoredRelativePath)
            : artifact.ExternalUri?.ToString();
        return new
        {
            id = artifact.Id,
            url,
            revisedPrompt = artifact.RevisedPrompt
        };
    }

    private static object ToModelWire(ImageGenerationModelItem item)
    {
        var capabilities = item.Capabilities;
        return new
        {
            profileId = item.ProfileId,
            providerName = item.ProviderName,
            name = item.Name,
            model = item.Model,
            description = item.Description,
            capabilities = new
            {
                sizes = capabilities.Sizes,
                qualities = capabilities.Qualities.Select(ToWireName),
                styles = capabilities.Styles.Select(ToWireName),
                maxCount = capabilities.MaxCount,
                maxPromptLength = capabilities.MaxPromptLength,
                backgrounds = (capabilities.Backgrounds ?? []).Select(ToWireName),
                outputFormats = (capabilities.OutputFormats ?? []).Select(ToWireName),
                moderations = (capabilities.Moderations ?? []).Select(ToWireName),
                supportsOutputCompression = capabilities.SupportsOutputCompression,
                customSize = capabilities.CustomSize is { } rules ? new
                {
                    multipleOf = rules.MultipleOf,
                    minAspectRatio = rules.MinAspectRatioDividend,
                    maxAspectRatio = rules.MaxAspectRatioDividend,
                    maxWidth = rules.MaxWidth,
                    maxHeight = rules.MaxHeight
                } : null
            }
        };
    }

    private static string ToWireName<TEnum>(TEnum value) where TEnum : struct, Enum =>
        value is ImageGenerationQuality.XHigh ? "xhigh" : value.ToString().ToLowerInvariant();

    private static TEnum? ReadOptionalEnum<TEnum>(JsonElement payload, string name) where TEnum : struct, Enum
    {
        var raw = ReadOptionalString(payload, name, 32);
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        return Enum.TryParse<TEnum>(raw, ignoreCase: true, out var parsed) && Enum.IsDefined(parsed)
            ? parsed
            : throw new ArgumentException($"不支持的 {name} 取值 '{raw}'。");
    }

    private static string? ReadOptionalString(JsonElement payload, string name, int maximumLength)
    {
        var value = ReadOptionalRawString(payload, name);
        return value is not null && value.Length > maximumLength
            ? throw new ArgumentException($"参数 {name} 过长（上限 {maximumLength} 字符）。")
            : value;
    }

    private static string? ReadOptionalRawString(JsonElement payload, string name)
        => payload.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString()
            : null;

    private static Guid? ReadOptionalGuid(JsonElement payload, params string[] names)
    {
        foreach (var name in names)
        {
            if (payload.TryGetProperty(name, out var prop)
                && prop.ValueKind == JsonValueKind.String
                && Guid.TryParse(prop.GetString(), out var guid))
            {
                return guid;
            }
        }

        return null;
    }

    private static int? ReadOptionalInt(JsonElement payload, string name)
        => payload.TryGetProperty(name, out var prop) && prop.TryGetInt32(out var value) ? value : null;
}
