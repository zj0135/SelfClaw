using SelfClaw.Core.Runtime;

namespace SelfClaw.Application.AgentActivity;

public sealed record AgentActivityContext(
    Guid TurnId,
    Guid ConversationId,
    string ConversationTitle,
    string AgentId,
    string AgentName,
    AgentExecutionMode ExecutionMode,
    DateTimeOffset StartedAtUtc);
