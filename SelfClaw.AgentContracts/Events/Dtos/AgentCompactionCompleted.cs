using SelfClaw.AgentContracts.Context.Dtos;
using SelfClaw.AgentContracts.Runtime.Dtos;

namespace SelfClaw.AgentContracts.Events.Dtos;

public sealed record AgentCompactionCompleted(Guid RunId, int Attempt, AgentContextSummary Summary,
    AgentTokenCount Before, AgentTokenCount After, AgentState State) : AgentEvent(RunId);
