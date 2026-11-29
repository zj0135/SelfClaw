using SelfClaw.LlmProvider.Client.Dtos;
using SelfClaw.LlmProvider.Errors;
using SelfClaw.LlmProvider.Profiles.Dtos;
using SelfClaw.LlmProvider.Protocols.Dtos;
using SelfClaw.LlmProvider.Vendors.Dtos;

namespace SelfClaw.LlmProvider.Providers.Implementations;

internal static class LlmModelResolver
{
    internal static LlmModel Resolve(LlmVendorDescriptor vendor, LlmModel model, LlmOperation operation)
    {
        var protocol = model.Protocol ?? ResolveDefault(vendor, operation);
        if (!vendor.Protocols.ContainsKey(protocol))
            throw new LlmProviderException($"Provider '{vendor.VendorId}' does not declare protocol '{protocol}'.");
        if (GetOperation(protocol) is { } actual && actual != operation)
            throw new NotSupportedException($"Protocol '{protocol}' does not serve {operation}.");
        return model with { Protocol = protocol };
    }

    private static string ResolveDefault(LlmVendorDescriptor vendor, LlmOperation operation)
    {
        var selected = operation switch
        {
            LlmOperation.Chat => vendor.Defaults?.Chat,
            LlmOperation.Images => vendor.Defaults?.Images,
            LlmOperation.Embeddings => vendor.Defaults?.Embeddings,
            _ => throw new ArgumentOutOfRangeException(nameof(operation))
        };
        if (selected is not null)
            return selected;
        var candidates = vendor.Protocols.Keys.Where(protocol => GetOperation(protocol) == operation).ToArray();
        return candidates.Length switch
        {
            1 => candidates[0],
            0 => throw new NotSupportedException($"Provider '{vendor.VendorId}' has no default protocol for {operation}."),
            _ => throw new LlmProviderException($"Provider '{vendor.VendorId}' has multiple {operation} protocols. Specify one or configure its default.")
        };
    }

    internal static LlmOperation? GetOperation(string protocol) => protocol switch
    {
        LlmProtocols.OpenAiChat or LlmProtocols.OpenAiResponses or LlmProtocols.AnthropicMessages => LlmOperation.Chat,
        LlmProtocols.OpenAiImages => LlmOperation.Images,
        LlmProtocols.OpenAiEmbeddings => LlmOperation.Embeddings,
        _ => null
    };
}
