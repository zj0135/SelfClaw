using SelfClaw.Core.Models;

namespace SelfClaw.Application.Automation;

public sealed record AutomationTaskSummary(
    AutomationTaskRecord Task,
    long HistoryBytes);
