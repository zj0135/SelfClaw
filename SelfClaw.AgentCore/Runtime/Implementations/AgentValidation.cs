using Microsoft.Extensions.AI;
using SelfClaw.AgentContracts.Runtime.Dtos;

namespace SelfClaw.AgentCore.Runtime.Implementations;

internal static class AgentValidation
{
    internal static void Limits(AgentLimits limits)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limits.MaxModelRequests, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(limits.MaxToolCalls, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(limits.MaxConsecutiveToolFailures, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(limits.MaxRepeatedToolBatches, 1);
    }

    internal static HashSet<string> History(IEnumerable<ChatMessage> messages)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var pending = new HashSet<string>(StringComparer.Ordinal);
        var receivingResults = false;
        foreach (var message in messages)
        {
            if (pending.Count > 0 && message.Role != ChatRole.Tool
                && (message.Role != ChatRole.Assistant || receivingResults))
                throw new ArgumentException("History contains unresolved tool calls.");
            if (pending.Count == 0)
                receivingResults = false;
            foreach (var content in message.Contents)
            {
                if (content is FunctionCallContent { InformationalOnly: false } call)
                {
                    if (message.Role != ChatRole.Assistant || string.IsNullOrWhiteSpace(call.CallId)
                        || !seen.Add(call.CallId))
                        throw new ArgumentException("History contains invalid or duplicate tool call IDs.");
                    pending.Add(call.CallId);
                }
                if (content is FunctionResultContent result)
                {
                    if (message.Role != ChatRole.Tool || !pending.Remove(result.CallId))
                        throw new ArgumentException("History contains an unmatched tool result.");
                    receivingResults = true;
                }
            }
        }
        if (pending.Count > 0)
            throw new ArgumentException("History contains unresolved tool calls.");
        return seen;
    }

    internal static AgentStopReason? Response(ChatResponse response, HashSet<string> seen)
    {
        if (response.FinishReason == ChatFinishReason.ContentFilter)
            return AgentStopReason.ContentFiltered;
        if (response.Messages.SelectMany(m => m.Contents).OfType<ErrorContent>().Any())
            return AgentStopReason.ModelFailure;
        if (response.FinishReason == ChatFinishReason.Length)
            return AgentStopReason.OutputLimit;
        if (response.FinishReason != ChatFinishReason.Stop && response.FinishReason != ChatFinishReason.ToolCalls)
            return AgentStopReason.InvalidResponse;
        var ids = new HashSet<string>(seen, StringComparer.Ordinal);
        var calls = response.Messages.SelectMany(m => m.Contents).OfType<FunctionCallContent>()
            .Where(c => !c.InformationalOnly).ToArray();
        if (response.Messages.Count == 0 || response.Messages.Any(m => m.Role != ChatRole.Assistant)
            || response.Messages.SelectMany(m => m.Contents).OfType<FunctionResultContent>().Any()
            || calls.Any(c => string.IsNullOrWhiteSpace(c.CallId) || !ids.Add(c.CallId))
            || (response.FinishReason == ChatFinishReason.ToolCalls && calls.Length == 0))
            return AgentStopReason.InvalidResponse;
        return null;
    }
}
