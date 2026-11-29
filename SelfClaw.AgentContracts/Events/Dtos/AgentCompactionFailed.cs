using SelfClaw.AgentContracts.Context.Dtos;

namespace SelfClaw.AgentContracts.Events.Dtos;

public sealed record AgentCompactionFailed(Guid RunId, int Attempt, AgentCompactionFailure Reason,
    string? Error = null) : AgentEvent(RunId);
