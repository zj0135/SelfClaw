using SelfClaw.Core.Models;

namespace SelfClaw.Presentation.Transcript;

internal sealed record PromptSubmissionSnapshot(
    string Prompt,
    ConversationRecord? Conversation,
    WorkspaceRoot? WorkspaceRoot,
    ToolPermissionMode ToolPermissionMode,
    Guid? ModelProfileId,
    string AgentId,
    GitWorkspaceMode WorkspaceMode,
    int SelectionVersion,
    Guid? ConversationId = null,
    string? ClientRequestId = null,
    IReadOnlyList<MessageAttachmentRecord>? Attachments = null);
