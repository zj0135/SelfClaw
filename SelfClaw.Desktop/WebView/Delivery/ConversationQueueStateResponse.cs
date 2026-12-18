using SelfClaw.Presentation.ConversationInputs;

namespace SelfClaw.Desktop.WebView.Delivery;

internal sealed record ConversationQueueStateResponse(string Type, Guid SubscriptionId, Guid ConversationId,
    long QueueRevision, bool Paused, string? PauseReason, bool CanSteer, string? SteerReason, Guid? SteerTargetTurnId,
    IReadOnlyList<ConversationQueueItem> Items, bool Truncated, string? RequestId);
