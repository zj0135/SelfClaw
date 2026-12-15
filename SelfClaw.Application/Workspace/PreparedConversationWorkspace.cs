using SelfClaw.Core.Models;

namespace SelfClaw.Application.Workspace;

public sealed record PreparedConversationWorkspace(WorkspaceRoot? WorkspaceRoot, Guid? ConversationId, bool Provisioned);
