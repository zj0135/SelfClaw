using SelfClaw.AgentContracts.Runtime.Dtos;

namespace SelfClaw.AgentContracts.Events.Dtos;

public sealed record AgentCompleted(Guid RunId, AgentResult Result) : AgentEvent(RunId);
