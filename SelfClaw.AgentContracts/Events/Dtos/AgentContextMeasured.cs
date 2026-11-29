using SelfClaw.AgentContracts.Context.Dtos;

namespace SelfClaw.AgentContracts.Events.Dtos;

public sealed record AgentContextMeasured(Guid RunId, long Revision, AgentTokenCount Count,
    int OutputTokenReserve, int? ContextWindowTokens) : AgentEvent(RunId);
