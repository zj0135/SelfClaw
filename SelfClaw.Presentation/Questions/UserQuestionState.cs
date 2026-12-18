namespace SelfClaw.Presentation.Questions;

public sealed record UserQuestionState(
    PendingUserQuestion? Question,
    string? ConversationTitle,
    long Revision);
