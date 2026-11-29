using SelfClaw.AgentContracts.Inputs.Dtos;

namespace SelfClaw.AgentContracts.Inputs.Abstractions;

public interface IAgentInputCommitter
{
    ValueTask<AgentInputCommitResult> CommitAsync(AgentInputCommitRequest request, CancellationToken cancellationToken);
}
