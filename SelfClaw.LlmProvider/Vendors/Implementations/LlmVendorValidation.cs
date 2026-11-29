using SelfClaw.LlmProvider.Connections.Dtos;
using SelfClaw.LlmProvider.Client.Dtos;
using SelfClaw.LlmProvider.Errors;
using SelfClaw.LlmProvider.Providers.Implementations;
using SelfClaw.LlmProvider.Vendors.Dtos;

namespace SelfClaw.LlmProvider.Vendors.Implementations;

internal static class LlmVendorValidation
{
    internal static void Validate(LlmVendorDescriptor vendor)
    {
        ArgumentNullException.ThrowIfNull(vendor);
        ArgumentException.ThrowIfNullOrWhiteSpace(vendor.VendorId);
        ArgumentException.ThrowIfNullOrWhiteSpace(vendor.DisplayName);
        if (vendor.DefaultEndpoint is not { IsAbsoluteUri: true, Scheme: "https" or "http" })
            throw new LlmProviderException("A provider DefaultEndpoint must be an absolute HTTP(S) URI.");
        if (vendor.Protocols is not { Count: > 0 })
            throw new LlmProviderException("A provider must declare at least one protocol.");
        if (!Enum.IsDefined(vendor.AuthKind))
            throw new LlmProviderException("Unknown provider authentication kind.");
        if (vendor.AuthKind is LlmCredentialKind.Header or LlmCredentialKind.Query && string.IsNullOrWhiteSpace(vendor.AuthName))
            throw new LlmProviderException("Header/Query authentication requires an auth name.");
        if (vendor.ModelListing is { } listing &&
            (listing.Protocol is not (LlmVendorModelListing.OpenAi or LlmVendorModelListing.Anthropic) || string.IsNullOrWhiteSpace(listing.Path)))
            throw new LlmProviderException("Unsupported or empty model listing configuration.");
        foreach (var (id, protocol) in vendor.Protocols)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(id);
            ArgumentNullException.ThrowIfNull(protocol);
            foreach (var parameter in protocol.Parameters ?? [])
            {
                if (string.IsNullOrWhiteSpace(parameter.Path) || !parameter.Path.StartsWith("$.", StringComparison.Ordinal))
                    throw new LlmProviderException("A parameter path must start with '$.'.");
            }
            foreach (var quirk in protocol.Quirks ?? []) ArgumentException.ThrowIfNullOrWhiteSpace(quirk.Id);
        }
        foreach (var quirk in vendor.Quirks ?? []) ArgumentException.ThrowIfNullOrWhiteSpace(quirk.Id);
        ValidateDefault(vendor, vendor.Defaults?.Chat, LlmOperation.Chat);
        ValidateDefault(vendor, vendor.Defaults?.Images, LlmOperation.Images);
        ValidateDefault(vendor, vendor.Defaults?.Embeddings, LlmOperation.Embeddings);
    }

    private static void ValidateDefault(LlmVendorDescriptor vendor, string? protocol, LlmOperation operation)
    {
        if (protocol is null)
            return;
        if (!vendor.Protocols.ContainsKey(protocol))
            throw new LlmProviderException($"Default {operation} protocol '{protocol}' is not declared by '{vendor.VendorId}'.");
        if (LlmModelResolver.GetOperation(protocol) is { } actual && actual != operation)
            throw new LlmProviderException($"Protocol '{protocol}' cannot be the default for {operation}.");
    }
}
