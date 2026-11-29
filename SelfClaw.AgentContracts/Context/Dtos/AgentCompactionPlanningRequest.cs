namespace SelfClaw.AgentContracts.Context.Dtos;

public sealed record AgentCompactionPlanningRequest(long Revision, IReadOnlyList<AgentContextUnit> Units,
    IReadOnlyList<long> EligibleSequences, AgentContextSummary? Summary, AgentTokenCount Count,
    AgentContextPolicy Policy, int OutputTokenReserve);
