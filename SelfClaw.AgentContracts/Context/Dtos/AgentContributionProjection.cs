namespace SelfClaw.AgentContracts.Context.Dtos;

public sealed record AgentContributionProjection(string SourceId, string ContributionId,
    AgentContextPosition Position = AgentContextPosition.BeforeHistory);
