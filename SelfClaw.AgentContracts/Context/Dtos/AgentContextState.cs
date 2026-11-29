namespace SelfClaw.AgentContracts.Context.Dtos;

public sealed record AgentContextState(
    IReadOnlyList<AgentContextSpan> Spans,
    AgentContextSummary? Summary = null,
    long Revision = 0);
