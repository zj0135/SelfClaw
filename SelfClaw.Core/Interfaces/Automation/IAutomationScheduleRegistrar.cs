namespace SelfClaw.Core.Interfaces;

/// <summary>
/// Scheduling seam. External scheduler triggers are rebuildable from automation_tasks, so the
/// registrar only converges a single schedule entry per task and never owns schedule state.
/// </summary>
public interface IAutomationScheduleRegistrar
{
    Task UpsertCronAsync(Guid taskId, string cronExpression, CancellationToken cancellationToken);

    Task UpsertOnceAsync(Guid taskId, DateTimeOffset scheduledForUtc, CancellationToken cancellationToken);

    Task RemoveAsync(Guid taskId, CancellationToken cancellationToken);
}
