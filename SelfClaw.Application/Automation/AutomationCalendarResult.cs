using SelfClaw.Core.Models;

namespace SelfClaw.Application.Automation;

public sealed record AutomationCalendarResult(
    IReadOnlyList<AutomationCalendarEvent> Events,
    bool Truncated);
