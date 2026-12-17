using SelfClaw.Core.Models;

namespace SelfClaw.Application.Automation;

public sealed record AutomationRunTranscriptData(
    ConversationRecord Conversation,
    IReadOnlyList<MessageRecord> Messages,
    IReadOnlyList<ConversationTurnRecord> Turns,
    IReadOnlyList<ToolExecutionRecord> ToolRuns,
    IReadOnlyList<ConversationCompactionRecord> Compactions);
