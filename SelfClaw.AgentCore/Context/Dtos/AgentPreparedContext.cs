using Microsoft.Extensions.AI;
using SelfClaw.AgentContracts.Context.Dtos;

namespace SelfClaw.AgentCore.Context.Dtos;

internal sealed record AgentPreparedContext(IReadOnlyList<ChatMessage> Messages, AgentTokenCount Count);
