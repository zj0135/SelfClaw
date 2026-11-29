using SelfClaw.LlmProvider.Connections.Dtos;
using SelfClaw.LlmProvider.Profiles.Dtos;

namespace SelfClaw.LlmProvider.Providers.Abstractions;

/// <summary>Discovers models using the factory's authenticated HTTP pipeline. The client is borrowed for this call.</summary>
public interface ILlmModelDiscovery
{
    Task<IReadOnlyList<LlmModelDescriptor>> ListModelsAsync(
        HttpClient httpClient, LlmConnection connection, CancellationToken cancellationToken = default);
}
