using System.Collections.Concurrent;
using SelfClaw.Core.Interfaces;

namespace SelfClaw.Tests.TestDoubles;

internal sealed class InMemorySecretProtector : ISecretProtector
{
    private readonly ConcurrentDictionary<string, string> _secrets = new(StringComparer.Ordinal);

    public Task<string> StoreSecretAsync(
        string secret,
        string? existingSecretRef = null,
        CancellationToken cancellationToken = default)
    {
        var key = string.IsNullOrWhiteSpace(existingSecretRef) ? $"secret:{Guid.NewGuid():D}" : existingSecretRef;
        _secrets[key] = secret;
        return Task.FromResult(key);
    }

    public Task<string?> RetrieveSecretAsync(string secretRef, CancellationToken cancellationToken = default)
        => Task.FromResult(_secrets.TryGetValue(secretRef, out var secret) ? secret : null);

    public Task DeleteSecretAsync(string secretRef, CancellationToken cancellationToken = default)
    {
        _secrets.TryRemove(secretRef, out _);
        return Task.CompletedTask;
    }
}
