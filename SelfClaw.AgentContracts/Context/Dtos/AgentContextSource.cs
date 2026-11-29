using SelfClaw.AgentContracts.Context.Abstractions;

namespace SelfClaw.AgentContracts.Context.Dtos;

public sealed record AgentContextSource(string Id, IAgentContextContributor Contributor, bool AllowInstructions = false);
