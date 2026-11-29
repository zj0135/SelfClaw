namespace SelfClaw.AgentContracts.Context.Dtos;

public sealed record AgentContextChanges(IReadOnlyList<AgentContextContribution> Upserts, IReadOnlyList<string>? RemoveIds = null);
