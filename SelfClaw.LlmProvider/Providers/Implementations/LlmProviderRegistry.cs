using SelfClaw.LlmProvider.Errors;
using SelfClaw.LlmProvider.Providers.Abstractions;
using SelfClaw.LlmProvider.Providers.Anthropic;
using SelfClaw.LlmProvider.Providers.DeepSeek;
using SelfClaw.LlmProvider.Providers.OpenAi;
using SelfClaw.LlmProvider.Vendors.Implementations;

namespace SelfClaw.LlmProvider.Providers.Implementations;

/// <summary>An immutable registry of built-in and caller-defined provider implementations.</summary>
public sealed class LlmProviderRegistry
{
    private readonly Dictionary<string, ILlmProvider> _providers;

    public LlmProviderRegistry(IEnumerable<ILlmProvider> providers)
    {
        ArgumentNullException.ThrowIfNull(providers);
        _providers = new(StringComparer.OrdinalIgnoreCase);
        foreach (var provider in providers)
        {
            ArgumentNullException.ThrowIfNull(provider);
            LlmVendorValidation.Validate(provider.Descriptor);
            if (!_providers.TryAdd(provider.Descriptor.VendorId, provider))
                throw new LlmProviderException($"Duplicate provider '{provider.Descriptor.VendorId}'. Use With to replace it explicitly.");
        }
    }

    public IReadOnlyCollection<ILlmProvider> Providers => _providers.Values;

    public static LlmProviderRegistry CreateDefault() =>
        new([new OpenAiProvider(), new AnthropicProvider(), new DeepSeekProvider()]);

    public ILlmProvider GetRequired(string providerId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerId);
        return _providers.TryGetValue(providerId, out var provider)
            ? provider
            : throw new LlmProviderException(
                $"No provider is registered for '{providerId}'. Known providers: {string.Join(", ", _providers.Keys)}.");
    }

    public LlmProviderRegistry With(ILlmProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        LlmVendorValidation.Validate(provider.Descriptor);
        var copy = new Dictionary<string, ILlmProvider>(_providers, StringComparer.OrdinalIgnoreCase)
        {
            [provider.Descriptor.VendorId] = provider
        };
        return new LlmProviderRegistry(copy.Values);
    }
}
