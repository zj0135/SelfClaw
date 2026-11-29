using SelfClaw.LlmProvider.Connections.Dtos;
using SelfClaw.LlmProvider.Providers.Abstractions;
using SelfClaw.LlmProvider.Protocols.Dtos;
using SelfClaw.LlmProvider.Vendors.Dtos;
using SelfClaw.LlmProvider.Vendors.Implementations;

namespace SelfClaw.LlmProvider.Providers.Anthropic;

public sealed class AnthropicProvider : ILlmProvider
{
    private static readonly LlmVendorDescriptor Definition = LlmVendorSnapshot.Create(new(
        "anthropic", "Anthropic", new Uri("https://api.anthropic.com/"),
        new Dictionary<string, LlmVendorProtocol> { [LlmProtocols.AnthropicMessages] = new() },
        AuthKind: LlmCredentialKind.Header,
        AuthName: "x-api-key",
        ModelListing: new(LlmVendorModelListing.Anthropic, "v1/models"),
        Defaults: new(Chat: LlmProtocols.AnthropicMessages)));

    public LlmVendorDescriptor Descriptor => Definition;
}
