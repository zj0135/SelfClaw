using SelfClaw.LlmProvider.Protocols.Dtos;

namespace SelfClaw.LlmProvider.Protocols.Implementations;

internal static class LlmProtocolParameters
{
    internal static void RequireEmpty(LlmProtocolContext context)
    {
        var protocol = context.Model.Protocol ?? throw new InvalidOperationException("No protocol was resolved.");
        if (context.Vendor.Protocols[protocol].Parameters is { Count: > 0 })
        {
            throw new NotSupportedException(
                $"Protocol '{context.Model.Protocol}' does not support a vendor parameter table. " +
                "Use its typed request options or a custom protocol engine.");
        }
    }
}
