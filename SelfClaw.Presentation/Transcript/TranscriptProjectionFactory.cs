using SelfClaw.Core.Interfaces;
using SelfClaw.Core.Options;

namespace SelfClaw.Presentation.Transcript;

internal sealed class TranscriptProjectionFactory : ITranscriptProjectionFactory
{
    private readonly StoragePaths _storagePaths;
    private readonly IMediaAssetUriResolver _assetUriResolver;

    public TranscriptProjectionFactory(StoragePaths storagePaths, IMediaAssetUriResolver assetUriResolver)
    {
        ArgumentNullException.ThrowIfNull(storagePaths);
        ArgumentNullException.ThrowIfNull(assetUriResolver);
        _storagePaths = storagePaths;
        _assetUriResolver = assetUriResolver;
    }

    public TranscriptProjection Create() => new(_storagePaths, _assetUriResolver);
}
