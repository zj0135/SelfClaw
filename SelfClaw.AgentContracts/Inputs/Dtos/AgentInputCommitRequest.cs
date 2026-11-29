using SelfClaw.AgentContracts.Runtime.Dtos;

namespace SelfClaw.AgentContracts.Inputs.Dtos;

public sealed record AgentInputCommitRequest(Guid BoundaryId, Guid RunId, long BaseRevision,
    IReadOnlyList<AgentSteerInput> Inputs, AgentState CandidateState);
