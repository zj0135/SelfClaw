namespace SelfClaw.AgentContracts.Runtime.Dtos;

public sealed record AgentLimits(
    int MaxModelRequests = 32,
    int MaxToolCalls = 128,
    int MaxConsecutiveToolFailures = 3,
    int MaxRepeatedToolBatches = 5);
