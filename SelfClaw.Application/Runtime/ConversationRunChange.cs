namespace SelfClaw.Application.Runtime;

public sealed record ConversationRunChange(
    ConversationRunHandle Handle,
    bool IsCompleted,
    bool PublishPersistedContent = true);
