using SelfClaw.AgentContracts.Context.Dtos;

namespace SelfClaw.AgentContracts.Context.Abstractions;

public interface IAgentContextProjector
{
    ValueTask<AgentContextProjection> ProjectAsync(AgentProjectionRequest request, CancellationToken cancellationToken);
}
