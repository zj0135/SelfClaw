using Microsoft.Extensions.AI;

namespace SelfClaw.AgentContracts.Context.Dtos;

public sealed record AgentContextUnit(
    long Sequence,
    IReadOnlyList<ChatMessage> Messages,
    AgentContextRetention Retention);
