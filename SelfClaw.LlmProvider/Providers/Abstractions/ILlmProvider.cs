using SelfClaw.LlmProvider.Providers.Implementations;
using SelfClaw.LlmProvider.Vendors.Dtos;

namespace SelfClaw.LlmProvider.Providers.Abstractions;

/// <summary>A reusable provider definition. Connections and credentials belong to individual calls.</summary>
public interface ILlmProvider
{
    LlmVendorDescriptor Descriptor { get; }

    /// <summary>Registers extensions for this provider only, once when a factory is constructed.</summary>
    void Configure(LlmProviderBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
    }
}
