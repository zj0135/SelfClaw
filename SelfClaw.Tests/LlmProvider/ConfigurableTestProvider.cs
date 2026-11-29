using SelfClaw.LlmProvider.Providers.Abstractions;
using SelfClaw.LlmProvider.Providers.Implementations;
using SelfClaw.LlmProvider.Vendors.Dtos;

namespace SelfClaw.Tests.LlmProvider;

internal sealed class ConfigurableTestProvider : ILlmProvider
{
    private readonly Action<LlmProviderBuilder>? _configure;

    internal ConfigurableTestProvider(LlmVendorDescriptor descriptor, Action<LlmProviderBuilder>? configure = null)
    {
        Descriptor = descriptor;
        _configure = configure;
    }

    public LlmVendorDescriptor Descriptor { get; }

    public void Configure(LlmProviderBuilder builder) => _configure?.Invoke(builder);
}
