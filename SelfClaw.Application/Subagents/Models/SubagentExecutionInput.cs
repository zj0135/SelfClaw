using SelfClaw.Core.Models;

namespace SelfClaw.Application.Subagents.Models;

internal sealed record SubagentExecutionInput(
    ConversationRecord Conversation,
    IReadOnlyList<ConversationTurnRecord> Turns,
    IReadOnlyList<MessageRecord> Messages,
    IReadOnlyList<ToolExecutionRecord> ToolRuns,
    IReadOnlyList<ConversationCompactionRecord> Compactions);
