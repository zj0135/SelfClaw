using FluentAssertions;
using SelfClaw.Application.ImageGeneration;
using SelfClaw.Core.Interfaces;
using SelfClaw.Core.Models;
using SelfClaw.Core.Options;
using SelfClaw.Core.Storage;

namespace SelfClaw.Tests.Application.ImageGeneration;

public sealed class ImageGenerationWorkbenchServiceTests
{
    [Fact]
    public async Task CancelJob_cancels_active_generation_and_returns_cancelled_result_while_caller_cancellation_rethrows()
    {
        var imageService = new BlockingImageGenerationService();
        var store = new RecordingGeneratedImageStore();
        var workbench = new ImageGenerationWorkbenchService(
            imageService,
            new EmptyProviderSettingsService(),
            store,
            new LocalFileAssetUriResolver(StoragePathDefaults.CreateDefault()));

        var jobTask = workbench.GenerateAsync(new ImageGenerationWorkbenchRequest(
            ModelProfileId: null,
            JobId: "job-cancel-1",
            Prompt: "a serene mountain lake"));
        await imageService.Entered.Task;

        workbench.CancelJob("job-cancel-1").Should().BeTrue();
        var result = await jobTask;
        result.Cancelled.Should().BeTrue();
        result.Images.Should().BeEmpty();
        store.PruneCalls.Should().Be(0);

        using var callerCts = new CancellationTokenSource();
        callerCts.Cancel();
        var action = () => workbench.GenerateAsync(
            new ImageGenerationWorkbenchRequest(null, "job-caller-cancel", "a lighthouse"),
            callerCts.Token);
        await action.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task GenerateAsync_resolves_stored_relative_path_through_media_asset_uri_resolver()
    {
        var root = Path.Combine(Path.GetTempPath(), "SelfClawTests", Guid.NewGuid().ToString("N"));
        var paths = StoragePathDefaults.Create(root, Path.Combine(root, "selfclaw.db"), Path.Combine(root, "secrets"));
        var resolver = new LocalFileAssetUriResolver(paths);
        var imageService = new FixedImageGenerationService(
        [
            new GeneratedImageItem(new byte[] { 1, 2, 3, 4 }, null, "revised"),
            new GeneratedImageItem(null, new Uri("https://cdn.example.com/remote.png"), "external")
        ]);
        var store = new RecordingGeneratedImageStore();
        var workbench = new ImageGenerationWorkbenchService(
            imageService,
            new EmptyProviderSettingsService(),
            store,
            resolver);

        var result = await workbench.GenerateAsync(new ImageGenerationWorkbenchRequest(null, "job-uri-1", "a lighthouse"));

        result.Images.Should().HaveCount(2);
        result.Images[0].StoredRelativePath.Should().Be("2026-12-16/test.png");
        result.Images[0].ImageUri.IsFile.Should().BeTrue();
        result.Images[0].ImageUri.AbsoluteUri.Should().EndWith("/generated-images/2026-12-16/test.png");
        result.Images[1].StoredRelativePath.Should().BeNull();
        result.Images[1].ImageUri.Should().Be(new Uri("https://cdn.example.com/remote.png"));
    }

    private sealed class BlockingImageGenerationService : IImageGenerationService
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<ImageGenerationResult> GenerateImagesAsync(
            Guid? modelProfileId,
            ImageGenerationRequest request,
            CancellationToken cancellationToken = default)
        {
            Entered.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return new ImageGenerationResult([], TimeSpan.Zero, modelProfileId);
        }

        public Task<ImageGenerationResult> GenerateImageEditsAsync(
            Guid? modelProfileId,
            ImageEditRequest request,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public ImageGenerationModelCapabilities GetModelCapabilities(string model)
            => new(["1024x1024"], [ImageGenerationQuality.Standard], [], 10, 4000);

        public Task<ImageGenerationModelCapabilities> GetCapabilitiesForProfileAsync(
            Guid? modelProfileId,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(GetModelCapabilities("gpt-image"));
        }
    }

    private sealed class FixedImageGenerationService(IReadOnlyList<GeneratedImageItem> items) : IImageGenerationService
    {
        public Task<ImageGenerationResult> GenerateImagesAsync(
            Guid? modelProfileId,
            ImageGenerationRequest request,
            CancellationToken cancellationToken = default)
            => Task.FromResult(new ImageGenerationResult(items, TimeSpan.FromSeconds(1), modelProfileId));

        public Task<ImageGenerationResult> GenerateImageEditsAsync(
            Guid? modelProfileId,
            ImageEditRequest request,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public ImageGenerationModelCapabilities GetModelCapabilities(string model)
            => new(["1024x1024"], [ImageGenerationQuality.Standard], [], 10, 4000);

        public Task<ImageGenerationModelCapabilities> GetCapabilitiesForProfileAsync(
            Guid? modelProfileId,
            CancellationToken cancellationToken = default)
            => Task.FromResult(GetModelCapabilities("gpt-image"));
    }

    private sealed class RecordingGeneratedImageStore : IGeneratedImageStore
    {
        public int PruneCalls { get; private set; }

        public Task<StoredGeneratedImage> SaveAsync(
            ReadOnlyMemory<byte> imageBytes,
            DateTimeOffset createdAtUtc,
            CancellationToken cancellationToken = default)
            => Task.FromResult(new StoredGeneratedImage(Guid.NewGuid(), "2026-12-16/test.png"));

        public void PruneExpired(DateTimeOffset nowUtc) => PruneCalls++;
    }

    private sealed class EmptyProviderSettingsService : IAiProviderSettingsService
    {
        public Task<AiProviderSettingsState> GetStateAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(new AiProviderSettingsState([], null, []));
        public Task<IReadOnlyList<AiModelConfiguration>> ListModelConfigurationsAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<AiModelConfiguration> SaveModelConfigurationAsync(AiModelConfiguration configuration, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task DeleteModelConfigurationAsync(string model, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<AiProviderView> SaveProviderAsync(SaveProviderCommand command, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task SetProviderEnabledAsync(Guid connectionId, bool enabled, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task DeleteProviderAsync(Guid connectionId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<AiModelView>> FetchAndMergeRemoteModelsAsync(Guid connectionId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ConnectivityCheckResult> CheckConnectivityAsync(Guid connectionId, Guid modelProfileId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<AiModelView> UpsertModelAsync(UpsertModelCommand command, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task SetModelEnabledAsync(Guid modelProfileId, bool enabled, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task SetAllModelsEnabledAsync(Guid connectionId, bool enabled, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task DeleteModelAsync(Guid modelProfileId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task SetDefaultModelAsync(string scope, Guid modelProfileId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
