using SelfClaw.LlmProvider.Protocols.Dtos;

namespace SelfClaw.LlmProvider.Protocols.Implementations;

internal static class LlmProtocolParameters
{
    internal static void RequireEmpty(LlmProtocolContext context)
    {
        if (context.Vendor.Protocols[context.Model.Protocol].Parameters is { Count: > 0 })
        {
            throw new NotSupportedException(
                $"Protocol '{context.Model.Protocol}' does not support a vendor parameter table. " +
                "Use its typed request options or a custom protocol engine.");
        }
    }
}
