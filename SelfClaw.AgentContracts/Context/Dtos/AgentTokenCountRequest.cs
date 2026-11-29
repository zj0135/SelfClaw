using Microsoft.Extensions.AI;

namespace SelfClaw.AgentContracts.Context.Dtos;

public sealed record AgentTokenCountRequest(IReadOnlyList<ChatMessage> Messages, ChatOptions Options);
