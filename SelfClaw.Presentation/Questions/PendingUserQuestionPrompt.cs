namespace SelfClaw.Presentation.Questions;

public sealed record PendingUserQuestionPrompt(
    Guid PromptId,
    string? Header,
    string Question,
    bool MultiSelect,
    IReadOnlyList<PendingUserQuestionOption> Options);
