using SelfClaw.Core.Models;

namespace SelfClaw.Core.Runtime;

/// <summary>
/// A single conversation turn's shared intent: which conversation and workspace it belongs to, the agent that
/// runs it, and the message history. Mode-specific inputs (for example Direct model / approval, or future external
/// runtime parameters) live on concrete subtypes such as <see cref="DirectChatTurnRequest"/> so a caller never fills
/// in fields the chosen runtime ignores. <see cref="Mode"/> selects the runtime adapter.
/// </summary>
public abstract record ChatTurnRequest(
    Guid TurnId,
    Guid ConversationId,
    WorkspaceRoot? WorkspaceRoot,
    AgentRuntimeDefinition Agent,
    IReadOnlyList<MessageRecord> Messages,
    IReadOnlyList<ConversationTurnRecord> Turns)
{
    /// <summary>The stable identifier for this logical turn, independent of its message fragments.</summary>
    public Guid TurnId { get; } = TurnId != Guid.Empty
        ? TurnId
        : throw new ArgumentException("Turn id cannot be empty.", nameof(TurnId));

    /// <summary>The runtime branch this request targets; used by the dispatcher to pick an adapter.</summary>
    public abstract AgentExecutionMode Mode { get; }
}
