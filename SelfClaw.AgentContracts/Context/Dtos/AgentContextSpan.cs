using SelfClaw.AgentContracts.Runtime.Dtos;

namespace SelfClaw.AgentContracts.Context.Dtos;

/// <summary>Describes consecutive messages in AgentState.Messages without duplicating their payload.</summary>
public sealed record AgentContextSpan(long Sequence, int MessageCount, AgentContextRetention Retention);
