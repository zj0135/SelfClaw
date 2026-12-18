namespace SelfClaw.Presentation.Activities;

public sealed record ActivityPanelState(
    Guid? ParentConversationId,
    IReadOnlyList<ActivityPanelSection> Sections,
    string? StateError = null,
    long CaptureSequence = 0);
