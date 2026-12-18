namespace SelfClaw.Presentation.Questions;

public sealed record PendingUserQuestion(
    Guid RequestId,
    Guid? ConversationId,
    IReadOnlyList<PendingUserQuestionPrompt> Prompts,
    string? ConversationTitle = null);
