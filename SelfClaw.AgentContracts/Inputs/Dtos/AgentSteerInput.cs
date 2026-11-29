using Microsoft.Extensions.AI;

namespace SelfClaw.AgentContracts.Inputs.Dtos;

public sealed record AgentSteerInput(string InputId, IReadOnlyList<ChatMessage> Messages);
