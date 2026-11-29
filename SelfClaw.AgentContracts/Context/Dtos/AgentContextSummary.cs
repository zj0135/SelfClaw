namespace SelfClaw.AgentContracts.Context.Dtos;

public sealed record AgentContextSummary(string Text, IReadOnlyList<AgentContextCoverage> Coverage);
