using SelfClaw.Core.Models;

namespace SelfClaw.Application.Runtime;

public sealed record RecordedTurnFinalizationRequest(
    ConversationTurnRecord Turn,
    MessageRecord? AssistantMessage,
    IReadOnlyList<ToolExecutionRecord> ToolExecutions,
    TurnFinalizationKind Kind,
    string? FinalText,
    string? ErrorMessage,
    TurnUsage? Usage,
    IReadOnlyList<ConversationCompactionRecord>? Compactions = null);
