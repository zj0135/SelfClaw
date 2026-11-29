namespace SelfClaw.AgentContracts.Inputs.Dtos;

public sealed record AgentInputCommitResult(AgentInputCommitStatus Status, string? Error = null);
