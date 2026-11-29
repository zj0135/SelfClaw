using SelfClaw.AgentContracts.Context.Dtos;

namespace SelfClaw.AgentContracts.Context.Abstractions;

public interface IAgentContextContributor
{
    ValueTask<AgentContextChanges> ContributeAsync(AgentContextContributionRequest request, CancellationToken cancellationToken);
}
