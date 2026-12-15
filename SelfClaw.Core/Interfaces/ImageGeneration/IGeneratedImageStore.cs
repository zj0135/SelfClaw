using SelfClaw.Core.Models;

namespace SelfClaw.Core.Interfaces;

public interface IGeneratedImageStore
{
    Task<StoredGeneratedImage> SaveAsync(
        ReadOnlyMemory<byte> imageBytes,
        DateTimeOffset createdAtUtc,
        CancellationToken cancellationToken = default);

    void PruneExpired(DateTimeOffset nowUtc);
}
