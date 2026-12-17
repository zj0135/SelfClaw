namespace SelfClaw.Application.Automation;

public sealed record AutomationSchedulePreviewResult(
    bool Ok,
    DateTimeOffset? NextRunAtUtc,
    string? ErrorCode,
    string? ErrorMessage);
