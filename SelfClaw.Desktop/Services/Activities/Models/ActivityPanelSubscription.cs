using SelfClaw.Presentation.Activities;

namespace SelfClaw.Desktop.Services.Activities.Models;

internal sealed record ActivityPanelSubscription(
    Guid SubscriptionId,
    Guid? ParentConversationId,
    long Generation,
    string? Cursor = null,
    Guid? DetailSelectionId = null,
    Guid? TaskId = null,
    int? BlockOffset = null,
    string? ContentVersion = null)
{
    internal ActivityPanelQuery ToQuery()
        => new(ParentConversationId, Cursor, DetailSelectionId, TaskId, BlockOffset, ContentVersion);
}
