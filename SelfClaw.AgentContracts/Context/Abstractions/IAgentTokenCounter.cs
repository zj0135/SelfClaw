using SelfClaw.AgentContracts.Context.Dtos;

namespace SelfClaw.AgentContracts.Context.Abstractions;

public interface IAgentTokenCounter
{
    ValueTask<AgentTokenCount> CountAsync(AgentTokenCountRequest request, CancellationToken cancellationToken);
}
