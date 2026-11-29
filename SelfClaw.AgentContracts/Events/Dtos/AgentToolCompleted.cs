using SelfClaw.AgentContracts.Tools.Dtos;

namespace SelfClaw.AgentContracts.Events.Dtos;

public sealed record AgentToolCompleted(Guid RunId, AgentToolCall Call, AgentToolResult Result)
    : AgentEvent(RunId);
