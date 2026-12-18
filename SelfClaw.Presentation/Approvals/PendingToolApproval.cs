using SelfClaw.Core.Runtime.Agent;

namespace SelfClaw.Presentation.Approvals;

public sealed record PendingToolApproval(
    Guid ToolExecutionId,
    Guid? ConversationId,
    string ToolName,
    string DisplayName,
    string Description,
    string ArgumentsJson,
    string? ConversationTitle = null,
    ToolSourceKind? SourceKind = null,
    string? SourceId = null,
    string? TransportSummary = null,
    string? AnnotationsJson = null);
