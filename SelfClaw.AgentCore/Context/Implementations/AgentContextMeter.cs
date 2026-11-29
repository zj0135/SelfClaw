using Microsoft.Extensions.AI;
using SelfClaw.AgentContracts.Context.Abstractions;
using SelfClaw.AgentContracts.Context.Dtos;
using SelfClaw.AgentContracts.Runtime.Dtos;
using SelfClaw.AgentCore.Errors;
using SelfClaw.AgentCore.Runtime.Implementations;

namespace SelfClaw.AgentCore.Context.Implementations;

internal sealed class AgentContextMeter
{
    private readonly IAgentTokenCounter? _counter;

    internal AgentContextMeter(IAgentTokenCounter? counter) => _counter = counter;

    internal async ValueTask<AgentTokenCount> CountAsync(IReadOnlyList<ChatMessage> messages,
        ChatOptions options, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_counter is null)
            return new(null);
        try
        {
            var request = new AgentTokenCountRequest(messages.Select(AgentSnapshot.Message).ToArray(), options.Clone());
            var count = await _counter.CountAsync(request, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (count is null || count.InputTokens < 0)
                throw new InvalidOperationException("Token counter returned an invalid count.");
            return count;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception exception)
        {
            throw new AgentExecutionException(AgentStopReason.ContextPreparationFailure, exception);
        }
    }

    internal static void EnsureFits(AgentTokenCount count, AgentContextPolicy policy, int reserve)
    {
        if (count.InputTokens is not long tokens)
        {
            if (policy.UnknownTokenPolicy == AgentUnknownTokenPolicy.Reject)
                throw new AgentExecutionException(AgentStopReason.ContextCountUnavailable,
                    new InvalidOperationException("Input token count is unavailable."));
        }
        else if (policy.ContextWindowTokens is int window && tokens > (long)window - reserve)
        {
            throw new AgentExecutionException(AgentStopReason.ContextWindowExceeded,
                new InvalidOperationException("The input and reserved output exceed the model context window."));
        }
    }
}
