namespace SelfClaw.Application.Questions;

public sealed record UserQuestionPromptSubmission(
    Guid PromptId,
    IReadOnlyList<string> SelectedLabels,
    string? OtherText);
