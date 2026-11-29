using Microsoft.Extensions.AI;

namespace SelfClaw.AgentContracts.Runtime.Dtos;

public sealed record AgentInput(IReadOnlyList<ChatMessage> Messages, AgentState? State = null);
