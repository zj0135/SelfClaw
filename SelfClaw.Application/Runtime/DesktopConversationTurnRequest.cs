using SelfClaw.Core.Models;
using SelfClaw.Core.Runtime;

namespace SelfClaw.Application.Runtime;

public sealed record DesktopConversationTurnRequest(
    ConversationRecord? Conversation,
    AgentRuntimeDefinition Agent,
    string Prompt,
    Guid? ModelProfileId,
    WorkspaceRoot? WorkspaceRoot,
    ToolPermissionMode ToolPermissionMode,
    Guid? ConversationId = null,
    ConversationInputClaim? InputClaim = null,
    IReadOnlyList<MessageAttachmentRecord>? Attachments = null);
