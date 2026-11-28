using SelfClaw.LlmProvider.Connections.Dtos;
using SelfClaw.LlmProvider.Errors;
using SelfClaw.LlmProvider.Vendors.Dtos;

namespace SelfClaw.LlmProvider.Vendors.Implementations;

internal static class LlmVendorValidation
{
    internal static void Validate(LlmVendorDescriptor vendor)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(vendor.VendorId);
        ArgumentException.ThrowIfNullOrWhiteSpace(vendor.DisplayName);
        if (vendor.DefaultEndpoint is not { IsAbsoluteUri: true, Scheme: "https" or "http" })
            throw new LlmVendorCatalogException("A vendor defaultEndpoint must be an absolute HTTP(S) URI.");
        if (vendor.Protocols is not { Count: > 0 })
            throw new LlmVendorCatalogException("A vendor must declare at least one protocol.");
        if (!Enum.IsDefined(vendor.AuthKind))
            throw new LlmVendorCatalogException("Unknown vendor authentication kind.");
        if (vendor.AuthKind is LlmCredentialKind.Header or LlmCredentialKind.Query && string.IsNullOrWhiteSpace(vendor.AuthName))
            throw new LlmVendorCatalogException("Header/Query authentication requires an auth name.");
        if (vendor.ModelListing is { } listing &&
            (listing.Protocol is not (LlmVendorModelListing.OpenAi or LlmVendorModelListing.Anthropic) || string.IsNullOrWhiteSpace(listing.Path)))
            throw new LlmVendorCatalogException("Unsupported or empty model listing configuration.");
        foreach (var (id, protocol) in vendor.Protocols)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(id);
            ArgumentNullException.ThrowIfNull(protocol);
            foreach (var parameter in protocol.Parameters ?? [])
            {
                if (string.IsNullOrWhiteSpace(parameter.Path) || !parameter.Path.StartsWith("$.", StringComparison.Ordinal))
                    throw new LlmVendorCatalogException("A parameter path must start with '$.'.");
            }
            foreach (var quirk in protocol.Quirks ?? []) ArgumentException.ThrowIfNullOrWhiteSpace(quirk.Id);
        }
        foreach (var quirk in vendor.Quirks ?? []) ArgumentException.ThrowIfNullOrWhiteSpace(quirk.Id);
    }
}
