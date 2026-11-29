using Microsoft.Extensions.AI;

namespace SelfClaw.AgentContracts.Context.Dtos;

public sealed record AgentContextProjection(ChatRole SummaryRole, string SummaryPrefix,
    AgentContextPosition SummaryPosition, IReadOnlyList<AgentContributionProjection> Contributions);
