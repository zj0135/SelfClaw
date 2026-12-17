using SelfClaw.Core.Models;

namespace SelfClaw.Application.Subagents.Models;

internal sealed record SubagentExecutionSnapshot(
    Guid TaskId,
    Guid ParentConversationId,
    ConversationTurnRecord Turn,
    MessageRecord? Message,
    IReadOnlyList<ToolExecutionRecord> ToolRuns,
    SubagentExecutionActivity Activity);
