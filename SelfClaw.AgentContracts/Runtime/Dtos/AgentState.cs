using Microsoft.Extensions.AI;
using SelfClaw.AgentContracts.Context.Dtos;

namespace SelfClaw.AgentContracts.Runtime.Dtos;

/// <summary>In-memory conversation state. Opaque SDK metadata is not a persistence format.</summary>
public sealed record AgentState(IReadOnlyList<ChatMessage> Messages, AgentContextState? Context = null,
    IReadOnlyList<AgentStoredContribution>? Contributions = null);
