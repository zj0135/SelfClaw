using Microsoft.Extensions.AI;
using SelfClaw.AgentContracts.Context.Abstractions;
using SelfClaw.AgentContracts.Context.Dtos;

namespace SelfClaw.AgentCore.Context.Implementations;

public sealed class DefaultContextProjector : IAgentContextProjector
{
    public ValueTask<AgentContextProjection> ProjectAsync(AgentProjectionRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(new AgentContextProjection(ChatRole.User,
            "Summary of earlier conversation (context only):\n", AgentContextPosition.BeforeHistory,
            request.Contributions.Select(item => new AgentContributionProjection(item.SourceId, item.Contribution.Id)).ToArray()));
    }
}
