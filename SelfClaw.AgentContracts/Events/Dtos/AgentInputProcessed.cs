using SelfClaw.AgentContracts.Inputs.Dtos;

namespace SelfClaw.AgentContracts.Events.Dtos;

public sealed record AgentInputProcessed(Guid RunId, AgentInputOutcome Outcome) : AgentEvent(RunId);
