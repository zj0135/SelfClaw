using System.Text.Json;
using SelfClaw.LlmProvider.Connections.Dtos;
using SelfClaw.LlmProvider.Profiles.Dtos;
using SelfClaw.LlmProvider.Providers.Abstractions;

namespace SelfClaw.Tests.LlmProvider;

internal sealed class CustomModelDiscovery : ILlmModelDiscovery
{
    public async Task<IReadOnlyList<LlmModelDescriptor>> ListModelsAsync(
        HttpClient httpClient, LlmConnection connection, CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.GetAsync("catalog", cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
        return document.RootElement.GetProperty("items").EnumerateArray()
            .Select(item => new LlmModelDescriptor(item.GetProperty("key").GetString() ?? string.Empty)).ToArray();
    }
}
