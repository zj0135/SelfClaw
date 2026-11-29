using SelfClaw.AgentContracts.Tools.Dtos;

namespace SelfClaw.AgentContracts.Tools.Abstractions;

public interface IAgentToolApproval
{
    ValueTask<AgentApprovalDecision> RequestApprovalAsync(AgentToolInvocationContext invocation, CancellationToken cancellationToken);
}
