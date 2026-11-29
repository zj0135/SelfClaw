using SelfClaw.AgentContracts.Tools.Dtos;

namespace SelfClaw.AgentContracts.Tools.Abstractions;

public interface IAgentExecutionBarrier
{
    ValueTask BeforeToolAsync(AgentToolInvocationContext invocation, AgentExecutionSnapshot snapshot, CancellationToken cancellationToken);
}
