using SelfClaw.Core.Models;

namespace SelfClaw.Application.Runtime;

public sealed record ConversationTranscriptSnapshot(
    IReadOnlyList<ConversationTurnRecord> Turns,
    IReadOnlyList<MessageRecord> Messages,
    IReadOnlyList<ToolExecutionRecord> ToolRuns,
    IReadOnlyList<ConversationCompactionRecord>? Compactions = null);
