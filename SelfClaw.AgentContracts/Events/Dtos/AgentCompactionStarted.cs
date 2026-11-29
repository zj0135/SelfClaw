using SelfClaw.AgentContracts.Context.Dtos;

namespace SelfClaw.AgentContracts.Events.Dtos;

public sealed record AgentCompactionStarted(Guid RunId, int Attempt, long Revision,
    IReadOnlyList<AgentContextCoverage> CandidateCoverage) : AgentEvent(RunId);
