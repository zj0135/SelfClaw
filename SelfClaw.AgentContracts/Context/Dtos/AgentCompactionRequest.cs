namespace SelfClaw.AgentContracts.Context.Dtos;

public sealed record AgentCompactionRequest(
    AgentContextSummary? PreviousSummary,
    IReadOnlyList<AgentContextUnit> Units,
    int MaxSummaryTokens);
