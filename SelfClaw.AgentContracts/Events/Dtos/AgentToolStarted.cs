using SelfClaw.AgentContracts.Tools.Dtos;

namespace SelfClaw.AgentContracts.Events.Dtos;

public sealed record AgentToolStarted(Guid RunId, AgentToolCall Call) : AgentEvent(RunId);
