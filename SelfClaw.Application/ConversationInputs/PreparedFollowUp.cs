using SelfClaw.Core.Models;
using SelfClaw.Core.Runtime;

namespace SelfClaw.Application.ConversationInputs;

internal sealed record PreparedFollowUp(
    AgentRuntimeDefinition Agent,
    WorkspaceRoot? WorkspaceRoot);
