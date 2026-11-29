namespace SelfClaw.AgentContracts.Context.Dtos;

public sealed record AgentProjectionRequest(AgentContextSummary? Summary, IReadOnlyList<AgentStoredContribution> Contributions);
