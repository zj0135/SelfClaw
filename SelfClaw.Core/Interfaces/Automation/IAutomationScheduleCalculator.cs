using SelfClaw.Core.Models;

namespace SelfClaw.Core.Interfaces;

/// <summary>
/// Computes next firing times, cron expressions, calendar projections and missed-run disposition
/// for automation schedules in the configured local time zone.
/// </summary>
public interface IAutomationScheduleCalculator
{
    AutomationMissedRunDisposition ClassifyMissed(DateTimeOffset lastDueUtc, DateTimeOffset nowUtc);

    bool TryComputeNextRun(
        AutomationTaskKind kind,
        AutomationScheduleSpec? schedule,
        DateTimeOffset fromUtc,
        out DateTimeOffset? nextRunAtUtc,
        out string? errorCode);

    bool TryBuildCronExpression(
        AutomationTaskKind kind,
        AutomationScheduleSpec? schedule,
        out string expression,
        out string? errorCode);

    IReadOnlyList<DateTimeOffset> ProjectOccurrences(
        AutomationTaskKind kind,
        AutomationScheduleSpec? schedule,
        DateTimeOffset fromUtc,
        DateTimeOffset toUtc,
        int limit);
}
