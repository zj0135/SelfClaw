using System.Collections.Frozen;
using SelfClaw.LlmProvider.Parameters.Dtos;
using SelfClaw.LlmProvider.Quirks.Dtos;
using SelfClaw.LlmProvider.Vendors.Dtos;

namespace SelfClaw.LlmProvider.Vendors.Implementations;

internal static class LlmVendorSnapshot
{
    internal static LlmVendorDescriptor Create(LlmVendorDescriptor descriptor)
    {
        LlmVendorValidation.Validate(descriptor);
        return descriptor with
        {
            Protocols = descriptor.Protocols.ToFrozenDictionary(
                pair => pair.Key,
                pair => pair.Value with
                {
                    Parameters = pair.Value.Parameters is { } parameters
                        ? Array.AsReadOnly(parameters.Select(CopyParameter).ToArray()) : null,
                    Quirks = CopyQuirks(pair.Value.Quirks)
                }, StringComparer.Ordinal),
            Quirks = CopyQuirks(descriptor.Quirks)
        };
    }

    private static LlmVendorParameter CopyParameter(LlmVendorParameter parameter) => parameter with
    {
        Sources = parameter.Sources is { } sources ? Array.AsReadOnly(sources.ToArray()) : null,
        Map = parameter.Map?.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase),
        Value = parameter.Value?.Clone()
    };

    private static IReadOnlyList<LlmQuirkRef>? CopyQuirks(IReadOnlyList<LlmQuirkRef>? quirks) =>
        quirks is null ? null : Array.AsReadOnly(quirks.Select(quirk => quirk with
        {
            Parameters = quirk.Parameters?.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase)
        }).ToArray());
}
