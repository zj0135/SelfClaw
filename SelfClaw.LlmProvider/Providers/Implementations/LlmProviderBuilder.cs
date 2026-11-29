using SelfClaw.LlmProvider.Providers.Abstractions;
using SelfClaw.LlmProvider.Protocols.Abstractions;
using SelfClaw.LlmProvider.Protocols.Implementations;
using SelfClaw.LlmProvider.Quirks.Abstractions;
using SelfClaw.LlmProvider.Quirks.Implementations;

namespace SelfClaw.LlmProvider.Providers.Implementations;

/// <summary>Provider-local extensions. Registrations never modify another provider's engines or policies.</summary>
public sealed class LlmProviderBuilder
{
    internal LlmProviderBuilder(LlmProtocolRegistry protocols, LlmQuirkRegistry quirks)
    {
        Protocols = protocols;
        Quirks = quirks;
    }

    internal LlmProtocolRegistry Protocols { get; private set; }
    internal LlmQuirkRegistry Quirks { get; private set; }
    internal ILlmModelPolicy? ModelPolicy { get; private set; }
    internal ILlmModelDiscovery? ModelDiscovery { get; private set; }

    public LlmProviderBuilder WithProtocol(ILlmProtocolEngine engine)
    {
        ArgumentNullException.ThrowIfNull(engine);
        Protocols = Protocols.With(engine);
        return this;
    }

    public LlmProviderBuilder WithQuirk(ILlmRequestQuirk quirk)
    {
        ArgumentNullException.ThrowIfNull(quirk);
        Quirks = Quirks.With(quirk);
        return this;
    }

    public LlmProviderBuilder UseModelPolicy(ILlmModelPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        ModelPolicy = policy;
        return this;
    }

    public LlmProviderBuilder UseModelDiscovery(ILlmModelDiscovery discovery)
    {
        ArgumentNullException.ThrowIfNull(discovery);
        ModelDiscovery = discovery;
        return this;
    }
}
