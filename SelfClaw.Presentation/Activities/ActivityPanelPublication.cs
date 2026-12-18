namespace SelfClaw.Presentation.Activities;

public sealed record ActivityPanelPublication(
    Guid SubscriptionId,
    long Revision,
    ActivityPanelState State,
    string? RequestId = null);
