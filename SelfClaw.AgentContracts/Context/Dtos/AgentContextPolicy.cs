namespace SelfClaw.AgentContracts.Context.Dtos;

public sealed record AgentContextPolicy(
    int? ContextWindowTokens = null,
    int? OutputTokenReserve = null,
    double CompactionTriggerRatio = 0.8,
    int KeepRecentUnits = 2,
    int MaxCompactionAttempts = 2,
    int MaxSummaryTokens = 1024,
    AgentUnknownTokenPolicy UnknownTokenPolicy = AgentUnknownTokenPolicy.Allow,
    int MaxContributions = 128);
