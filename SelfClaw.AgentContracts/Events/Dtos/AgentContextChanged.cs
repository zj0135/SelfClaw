using SelfClaw.AgentContracts.Context.Dtos;
using SelfClaw.AgentContracts.Runtime.Dtos;

namespace SelfClaw.AgentContracts.Events.Dtos;

public sealed record AgentContextChanged(Guid RunId, AgentContextBoundary Boundary, AgentState State) : AgentEvent(RunId);
