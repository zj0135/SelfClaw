using SelfClaw.AgentContracts.Context.Dtos;

namespace SelfClaw.AgentContracts.Context.Abstractions;

public interface IAgentCompactionPlanner
{
    ValueTask<AgentCompactionPlan?> PlanAsync(AgentCompactionPlanningRequest request, CancellationToken cancellationToken);
}
