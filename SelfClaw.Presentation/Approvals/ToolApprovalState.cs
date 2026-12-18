namespace SelfClaw.Presentation.Approvals;

public sealed record ToolApprovalState(
    PendingToolApproval? Approval,
    string? ConversationTitle,
    long Revision);
