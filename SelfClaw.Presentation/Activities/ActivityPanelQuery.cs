namespace SelfClaw.Presentation.Activities;

public sealed record ActivityPanelQuery(
    Guid? ParentConversationId,
    string? Cursor = null,
    Guid? DetailSelectionId = null,
    Guid? TaskId = null,
    int? BlockOffset = null,
    string? ContentVersion = null);
