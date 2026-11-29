using Microsoft.Extensions.AI;

namespace SelfClaw.AgentContracts.Events.Dtos;

public sealed record AgentModelUpdate(Guid RunId, int RequestNumber, ChatResponseUpdate Update)
    : AgentEvent(RunId);
