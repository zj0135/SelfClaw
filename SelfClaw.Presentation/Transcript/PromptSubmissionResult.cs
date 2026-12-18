namespace SelfClaw.Presentation.Transcript;

public sealed record PromptSubmissionResult(
    bool Accepted,
    string? Error = null,
    Guid? ConversationId = null);
