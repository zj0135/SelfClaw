namespace SelfClaw.Presentation.ConversationInputs;

public sealed record ConversationQueueState(
    Guid ConversationId,
    long QueueRevision,
    bool Paused,
    string? PauseReason,
    bool CanSteer,
    string? SteerReason,
    Guid? SteerTargetTurnId,
    IReadOnlyList<ConversationQueueItem> Items,
    bool Truncated = false);
