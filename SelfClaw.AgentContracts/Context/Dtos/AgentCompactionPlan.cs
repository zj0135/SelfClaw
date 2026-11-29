namespace SelfClaw.AgentContracts.Context.Dtos;

public sealed record AgentCompactionPlan(long Revision, IReadOnlyList<long> Sequences, int MaxSummaryTokens);
