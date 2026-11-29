using SelfClaw.AgentContracts.Runtime.Dtos;

namespace SelfClaw.AgentContracts.Tools.Dtos;

/// <summary>Execution evidence, which may contain unresolved calls; not a resume instruction.</summary>
public sealed record AgentExecutionSnapshot(Guid RunId, AgentState Context, IReadOnlyList<AgentToolCall> PendingCalls);
