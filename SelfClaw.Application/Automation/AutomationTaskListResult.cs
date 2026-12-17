namespace SelfClaw.Application.Automation;

public sealed record AutomationTaskListResult(
    IReadOnlyList<AutomationTaskSummary> Tasks,
    long HistoryBytes);
