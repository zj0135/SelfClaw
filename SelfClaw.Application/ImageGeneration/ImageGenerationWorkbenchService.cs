using System.Collections.Concurrent;
using SelfClaw.Core.Interfaces;
using SelfClaw.Core.Models;
using SelfClaw.Core.Storage;

namespace SelfClaw.Application.ImageGeneration;

/// <summary>
/// Application workbench service for image generation and editing: aggregates image-capable models,
/// tracks cancellable job lifetimes, validates inputs against per-model capability limits, and
/// delegates generated file persistence and 7-day retention pruning to <see cref="IGeneratedImageStore"/>.
/// </summary>
public sealed class ImageGenerationWorkbenchService
{
    public const int MaxIdentifierLength = 128;
    public const int MaxCount = 10;
    public const int MaxSizeLength = 32;

    // Base64 spends four characters per three bytes; the ceiling is checked before decoding so an
    // oversized paste is refused before its decoded buffer is allocated. Shares the attachment limit
    // instead of inventing a second one.
    private const int MaximumBase64Length = (AttachmentPathRules.MaximumByteLength + 2) / 3 * 4;

    private readonly IImageGenerationService _imageService;
    private readonly IAiProviderSettingsService _providerSettingsService;
    private readonly IGeneratedImageStore _imageStore;
    private readonly IMediaAssetUriResolver _assetUriResolver;
    private readonly TimeProvider _timeProvider;
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _activeJobs = new(StringComparer.Ordinal);

    public ImageGenerationWorkbenchService(
        IImageGenerationService imageService,
        IAiProviderSettingsService providerSettingsService,
        IGeneratedImageStore imageStore,
        IMediaAssetUriResolver assetUriResolver)
        : this(imageService, providerSettingsService, imageStore, assetUriResolver, TimeProvider.System)
    {
    }

    internal ImageGenerationWorkbenchService(
        IImageGenerationService imageService,
        IAiProviderSettingsService providerSettingsService,
        IGeneratedImageStore imageStore,
        IMediaAssetUriResolver assetUriResolver,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(imageService);
        ArgumentNullException.ThrowIfNull(providerSettingsService);
        ArgumentNullException.ThrowIfNull(imageStore);
        ArgumentNullException.ThrowIfNull(assetUriResolver);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _imageService = imageService;
        _providerSettingsService = providerSettingsService;
        _imageStore = imageStore;
        _assetUriResolver = assetUriResolver;
        _timeProvider = timeProvider;
    }

    public async Task<IReadOnlyList<ImageGenerationModelItem>> ListModelsAsync(
        CancellationToken cancellationToken = default)
    {
        var state = await _providerSettingsService.GetStateAsync(cancellationToken).ConfigureAwait(false);
        var models = new List<ImageGenerationModelItem>();

        foreach (var provider in state.Providers.Where(p => p.Enabled))
        {
            foreach (var model in provider.Models.Where(m => m.Enabled && m.ApiFormat == AiProviderApiFormat.OpenAIImages))
            {
                var capabilities = _imageService.GetModelCapabilities(model.Model);
                models.Add(new ImageGenerationModelItem(
                    model.ModelProfileId,
                    provider.Name,
                    model.Name,
                    model.Model,
                    model.Configuration?.Description ?? $"{provider.Name} 图像生成模型",
                    capabilities));
            }
        }

        return models;
    }

    public async Task<ImageGenerationWorkbenchResult> GenerateAsync(
        ImageGenerationWorkbenchRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var capabilities = await _imageService
            .GetCapabilitiesForProfileAsync(request.ModelProfileId, cancellationToken)
            .ConfigureAwait(false);
        var coreRequest = new ImageGenerationRequest(
            ValidatePrompt(request.Prompt, capabilities.MaxPromptLength),
            ValidateCount(request.Count),
            ValidateOptionalLength(request.Size, "size", MaxSizeLength),
            request.Quality,
            request.Style,
            request.Background,
            request.OutputFormat,
            request.OutputCompression,
            request.Moderation);

        return await RunJobAsync(
            ValidateOptionalLength(request.JobId, "jobId", MaxIdentifierLength),
            request.ModelProfileId,
            (id, token) => _imageService.GenerateImagesAsync(id, coreRequest, token),
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<ImageGenerationWorkbenchResult> EditAsync(
        ImageEditWorkbenchRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var capabilities = await _imageService
            .GetCapabilitiesForProfileAsync(request.ModelProfileId, cancellationToken)
            .ConfigureAwait(false);
        var imageBase64 = ValidateRequiredLength(request.ImageBase64, "imageBase64", MaximumBase64Length);
        var image = DecodeBase64(imageBase64, "参考图");
        var coreRequest = new ImageEditRequest(
            image,
            ValidatePrompt(request.Prompt, capabilities.MaxPromptLength),
            ValidateCount(request.Count),
            ValidateOptionalLength(request.Size, "size", MaxSizeLength),
            request.Quality,
            request.Background,
            request.OutputFormat,
            request.OutputCompression);

        return await RunJobAsync(
            ValidateOptionalLength(request.JobId, "jobId", MaxIdentifierLength),
            request.ModelProfileId,
            (id, token) => _imageService.GenerateImageEditsAsync(id, coreRequest, token),
            cancellationToken).ConfigureAwait(false);
    }

    public bool CancelJob(string? jobId)
    {
        var validated = ValidateRequiredLength(jobId, "jobId", MaxIdentifierLength);
        if (!_activeJobs.TryGetValue(validated, out var source))
        {
            return false;
        }

        try
        {
            // The owning request disposes the source in its finally block; disposal can win the
            // race against this lookup, in which case the job has already finished.
            source.Cancel();
            return true;
        }
        catch (ObjectDisposedException)
        {
            return false;
        }
    }

    private async Task<ImageGenerationWorkbenchResult> RunJobAsync(
        string? jobId,
        Guid? modelProfileId,
        Func<Guid?, CancellationToken, Task<ImageGenerationResult>> operation,
        CancellationToken cancellationToken)
    {
        using var jobSource = jobId is null ? null : CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (jobId is not null && jobSource is not null)
        {
            _activeJobs[jobId] = jobSource;
        }

        try
        {
            var result = await operation(modelProfileId, jobSource?.Token ?? cancellationToken).ConfigureAwait(false);
            var artifacts = await PersistImagesAsync(result, _timeProvider.GetUtcNow(), cancellationToken).ConfigureAwait(false);
            return new ImageGenerationWorkbenchResult(artifacts, result.Duration, result.ModelProfileId);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException) when (jobSource is not null && jobSource.IsCancellationRequested)
        {
            return new ImageGenerationWorkbenchResult([], TimeSpan.Zero, modelProfileId, Cancelled: true);
        }
        finally
        {
            if (jobId is not null)
            {
                _activeJobs.TryRemove(jobId, out _);
            }
        }
    }

    private async Task<IReadOnlyList<GeneratedImageArtifact>> PersistImagesAsync(
        ImageGenerationResult result,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        _imageStore.PruneExpired(now);

        var artifacts = new List<GeneratedImageArtifact>(result.Images.Count);
        foreach (var item in result.Images)
        {
            if (item.ImageBytes is { IsEmpty: false } bytes)
            {
                var stored = await _imageStore.SaveAsync(bytes, now, cancellationToken).ConfigureAwait(false);
                artifacts.Add(new GeneratedImageArtifact(
                    stored.Id.ToString("N"),
                    _assetUriResolver.ResolveGeneratedImageUri(stored.RelativePath),
                    stored.RelativePath,
                    ExternalUri: null,
                    item.RevisedPrompt));
            }
            else if (item.ImageUri is { } imageUri)
            {
                // A gateway that ignores the byte request answers with its own URL; it is not ours to cache.
                artifacts.Add(new GeneratedImageArtifact(
                    Guid.NewGuid().ToString("N"),
                    imageUri,
                    StoredRelativePath: null,
                    ExternalUri: imageUri,
                    item.RevisedPrompt));
            }
        }

        return artifacts;
    }

    private static string ValidatePrompt(string? rawPrompt, int maxPromptLength)
    {
        var prompt = ValidateRequiredLength(rawPrompt, "prompt", maxPromptLength).Trim();
        return string.IsNullOrEmpty(prompt)
            ? throw new ArgumentException("请输入你想生成的图片描述。")
            : prompt;
    }

    private static int ValidateCount(int? rawCount)
    {
        var count = rawCount ?? 1;
        return count is >= 1 and <= MaxCount
            ? count
            : throw new ArgumentException($"生成数量需在 1 到 {MaxCount} 之间。");
    }

    private static string ValidateRequiredLength(string? value, string name, int maximumLength)
        => ValidateOptionalLength(value, name, maximumLength)
            ?? throw new ArgumentException($"缺少必填参数 {name}。");

    private static string? ValidateOptionalLength(string? value, string name, int maximumLength)
    {
        if (value is null)
        {
            return null;
        }

        return value.Length > maximumLength
            ? throw new ArgumentException($"参数 {name} 过长（上限 {maximumLength} 字符）。")
            : value;
    }

    private static byte[] DecodeBase64(string base64OrDataUri, string label)
    {
        try
        {
            return Convert.FromBase64String(StripDataUriPrefix(base64OrDataUri));
        }
        catch (FormatException exception)
        {
            throw new ArgumentException($"{label}数据无效，请重新选择图片。", nameof(base64OrDataUri), exception);
        }
    }

    private static string StripDataUriPrefix(string base64OrDataUri)
    {
        var commaIndex = base64OrDataUri.IndexOf(',');
        return base64OrDataUri.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && commaIndex >= 0
            ? base64OrDataUri[(commaIndex + 1)..]
            : base64OrDataUri;
    }
}
