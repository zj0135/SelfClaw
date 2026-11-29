using Microsoft.Extensions.AI;

namespace SelfClaw.AgentContracts.Context.Dtos;

public sealed record AgentContextContribution(string Id, IReadOnlyList<ChatMessage> Messages,
    AgentContributionScope Scope = AgentContributionScope.Request,
    AgentContributionUpdate Update = AgentContributionUpdate.Add);
