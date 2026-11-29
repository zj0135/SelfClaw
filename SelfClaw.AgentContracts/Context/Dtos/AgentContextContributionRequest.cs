using SelfClaw.AgentContracts.Runtime.Dtos;

namespace SelfClaw.AgentContracts.Context.Dtos;

public sealed record AgentContextContributionRequest(Guid RunId, AgentContextBoundary Boundary,
    int ModelRequests, AgentState State);
