using SelfClaw.LlmProvider.Connections.Dtos;
using SelfClaw.LlmProvider.Profiles.Dtos;
using SelfClaw.LlmProvider.Profiles.Implementations;
using SelfClaw.LlmProvider.Providers.Abstractions;
using SelfClaw.LlmProvider.Vendors.Dtos;

namespace SelfClaw.LlmProvider.Providers.Implementations;

internal sealed class DescriptorModelDiscovery : ILlmModelDiscovery
{
    private readonly LlmVendorDescriptor _descriptor;

    internal DescriptorModelDiscovery(LlmVendorDescriptor descriptor)
    {
        _descriptor = descriptor;
    }

    public Task<IReadOnlyList<LlmModelDescriptor>> ListModelsAsync(
        HttpClient httpClient, LlmConnection connection, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(connection);
        cancellationToken.ThrowIfCancellationRequested();
        if (_descriptor.ModelListing is not { } listing)
            throw new NotSupportedException($"Provider '{_descriptor.VendorId}' does not support model discovery.");
        return LlmModelListReader.ReadAsync(httpClient, connection, listing, cancellationToken);
    }
}
