namespace SelfClaw.Presentation.Activities;

public sealed record ActivityPanelSubscription(
    Guid SubscriptionId,
    Guid? ParentConversationId,
    long Generation,
    string? Cursor = null,
    Guid? DetailSelectionId = null,
    Guid? TaskId = null,
    int? BlockOffset = null,
    string? ContentVersion = null)
{
    public ActivityPanelQuery ToQuery()
        => new(ParentConversationId, Cursor, DetailSelectionId, TaskId, BlockOffset, ContentVersion);
}
