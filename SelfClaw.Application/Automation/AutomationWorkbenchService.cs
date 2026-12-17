using System.Text.Json;
using SelfClaw.Application.Settings;
using SelfClaw.Core.Interfaces;
using SelfClaw.Core.Models;
using SelfClaw.Core.Runtime;

namespace SelfClaw.Application.Automation;

/// <summary>
/// Application workbench service for automation task queries, calendar projection, task upsert,
/// manual execution, cancellation, history reclamation, and settings persistence.
/// </summary>
public sealed class AutomationWorkbenchService
{
    private const string SettingsNodeName = "automation";
    private static readonly JsonSerializerOptions SettingsJsonOptions = new(JsonSerializerDefaults.Web);

    private readonly IAutomationTaskStore _taskStore;
    private readonly IAutomationRunStore _runStore;
    private readonly IAutomationTaskService _taskService;
    private readonly IAutomationScheduleCalculator _calculator;
    private readonly AutomationSchedulerHost _scheduler;
    private readonly AutomationChangeNotifier _notifier;
    private readonly AutomationRunCancellationRegistry _cancellations;
    private readonly IConversationRepository _conversations;
    private readonly IConversationTurnRepository _turns;
    private readonly IConversationCompactionRepository _compactions;
    private readonly IUsageStatisticsReader _usage;
    private readonly DesktopSettingsJsonStore _settingsStore;
    private readonly TimeProvider _timeProvider;

    public AutomationWorkbenchService(
        IAutomationTaskStore taskStore,
        IAutomationRunStore runStore,
        IAutomationTaskService taskService,
        IAutomationScheduleCalculator calculator,
        AutomationSchedulerHost scheduler,
        AutomationChangeNotifier notifier,
        AutomationRunCancellationRegistry cancellations,
        IConversationRepository conversations,
        IConversationTurnRepository turns,
        IConversationCompactionRepository compactions,
        IUsageStatisticsReader usage,
        DesktopSettingsJsonStore settingsStore)
        : this(
            taskStore,
            runStore,
            taskService,
            calculator,
            scheduler,
            notifier,
            cancellations,
            conversations,
            turns,
            compactions,
            usage,
            settingsStore,
            TimeProvider.System)
    {
    }

    internal AutomationWorkbenchService(
        IAutomationTaskStore taskStore,
        IAutomationRunStore runStore,
        IAutomationTaskService taskService,
        IAutomationScheduleCalculator calculator,
        AutomationSchedulerHost scheduler,
        AutomationChangeNotifier notifier,
        AutomationRunCancellationRegistry cancellations,
        IConversationRepository conversations,
        IConversationTurnRepository turns,
        IConversationCompactionRepository compactions,
        IUsageStatisticsReader usage,
        DesktopSettingsJsonStore settingsStore,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(taskStore);
        ArgumentNullException.ThrowIfNull(runStore);
        ArgumentNullException.ThrowIfNull(taskService);
        ArgumentNullException.ThrowIfNull(calculator);
        ArgumentNullException.ThrowIfNull(scheduler);
        ArgumentNullException.ThrowIfNull(notifier);
        ArgumentNullException.ThrowIfNull(cancellations);
        ArgumentNullException.ThrowIfNull(conversations);
        ArgumentNullException.ThrowIfNull(turns);
        ArgumentNullException.ThrowIfNull(compactions);
        ArgumentNullException.ThrowIfNull(usage);
        ArgumentNullException.ThrowIfNull(settingsStore);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _taskStore = taskStore;
        _runStore = runStore;
        _taskService = taskService;
        _calculator = calculator;
        _scheduler = scheduler;
        _notifier = notifier;
        _cancellations = cancellations;
        _conversations = conversations;
        _turns = turns;
        _compactions = compactions;
        _usage = usage;
        _settingsStore = settingsStore;
        _timeProvider = timeProvider;
    }

    public event Action<string, Guid?, Guid?>? Changed
    {
        add => _notifier.Changed += value;
        remove => _notifier.Changed -= value;
    }

    public async Task<AutomationTaskListResult> ListTasksAsync(CancellationToken cancellationToken = default)
    {
        var tasks = await _taskStore.ListAsync(cancellationToken).ConfigureAwait(false);
        var usage = await _taskService.GetHistoryUsageAsync(cancellationToken).ConfigureAwait(false);
        var bytesByTask = usage.Tasks.ToDictionary(item => item.TaskId, item => item.Bytes);
        var summaries = tasks
            .Select(task => new AutomationTaskSummary(task, bytesByTask.GetValueOrDefault(task.Id)))
            .ToArray();
        return new AutomationTaskListResult(summaries, usage.TotalBytes);
    }

    public async Task<AutomationCalendarResult> ListCalendarAsync(
        DateTimeOffset fromUtc,
        DateTimeOffset toUtc,
        CancellationToken cancellationToken = default)
    {
        if (toUtc <= fromUtc)
        {
            throw new ArgumentException("A valid fromUtc/toUtc range is required.", nameof(toUtc));
        }

        var now = _timeProvider.GetUtcNow();
        var limit = AutomationDefaults.ProjectionLimit;
        var tasks = await _taskStore.ListAsync(cancellationToken).ConfigureAwait(false);
        var tasksById = tasks.ToDictionary(task => task.Id);
        var allRuns = await _runStore.ListAsync(null, limit, cancellationToken).ConfigureAwait(false);
        var runsByTask = allRuns.GroupBy(run => run.TaskId)
            .ToDictionary(group => group.Key, group => (IReadOnlyList<AutomationRunRecord>)group.ToArray());

        var events = new List<AutomationCalendarEvent>();
        AppendRunEvents(events, allRuns, tasksById, fromUtc, toUtc);
        var truncated = AppendTaskEvents(events, tasks, runsByTask, fromUtc, toUtc, now, limit);

        events.Sort((left, right) => left.AtUtc.CompareTo(right.AtUtc));
        if (events.Count > limit)
        {
            events.RemoveRange(limit, events.Count - limit);
            truncated = true;
        }

        return new AutomationCalendarResult(events.ToArray(), truncated);
    }

    public async Task<IReadOnlyList<AutomationRunRecord>> ListRunsAsync(
        Guid? taskId,
        AutomationRunStatus? status,
        int? limit,
        CancellationToken cancellationToken = default)
    {
        var clampedLimit = Math.Clamp(limit ?? 100, 1, AutomationDefaults.ProjectionLimit);
        var runs = await _runStore.ListAsync(taskId, clampedLimit, cancellationToken).ConfigureAwait(false);
        return status is null
            ? runs
            : runs.Where(run => run.Status == status.Value).ToArray();
    }

    public async Task<AutomationRunDetail?> GetRunDetailAsync(
        Guid runId,
        CancellationToken cancellationToken = default)
    {
        var run = await _runStore.GetAsync(runId, cancellationToken).ConfigureAwait(false);
        if (run is null)
        {
            return null;
        }

        var task = await _taskStore.GetAsync(run.TaskId, cancellationToken).ConfigureAwait(false);
        var transcriptData = await LoadTranscriptDataAsync(run, cancellationToken).ConfigureAwait(false);
        var usage = run.ConversationId is Guid conversationId
            ? await _usage.GetConversationUsageAsync(conversationId, cancellationToken).ConfigureAwait(false)
            : null;
        return new AutomationRunDetail(run, task, transcriptData, usage);
    }

    public async Task<AutomationTaskSaveResult> SaveTaskAsync(
        AutomationTaskUpsertCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        var existing = command.Id is Guid id
            ? await _taskStore.GetAsync(id, cancellationToken).ConfigureAwait(false)
            : null;
        var now = _timeProvider.GetUtcNow();
        var title = (command.Title ?? existing?.Title ?? string.Empty).Trim();
        var status = command.Status ?? existing?.Status ?? AutomationTaskStatus.Open;
        var task = new AutomationTaskRecord(
            existing?.Id ?? command.Id ?? Guid.NewGuid(),
            title,
            command.Notes ?? existing?.Notes ?? string.Empty,
            command.Kind,
            command.Kind == AutomationTaskKind.None ? null : command.Schedule,
            existing?.NextRunAtUtc,
            command.Prompt,
            command.Instructions ?? existing?.Instructions ?? string.Empty,
            command.ToolPolicy ?? existing?.ToolPolicy ?? "system",
            command.PluginIds ?? existing?.PluginIds ?? [],
            command.SkillIds ?? existing?.SkillIds ?? [],
            command.McpServerIds ?? existing?.McpServerIds ?? [],
            command.HasModelProfileId ? command.ModelProfileId : existing?.ModelProfileId,
            command.HasWorkspaceRootId ? command.WorkspaceRootId : existing?.WorkspaceRootId,
            existing?.ToolPermissionMode ?? ToolPermissionMode.RequireApproval,
            status,
            status == AutomationTaskStatus.Done
                ? command.CompletedAtUtc ?? existing?.CompletedAtUtc ?? now
                : null,
            command.Prompt is null ? command.DueAtUtc ?? existing?.DueAtUtc : null,
            command.IsEnabled ?? existing?.IsEnabled ?? true,
            existing?.LastRunAtUtc,
            existing?.LastRunStatus,
            existing?.CreatedAtUtc ?? now,
            now);

        return await _taskService.SaveAsync(task, cancellationToken).ConfigureAwait(false);
    }

    public AutomationSchedulePreviewResult PreviewSchedule(
        AutomationTaskKind kind,
        AutomationScheduleSpec? schedule)
    {
        if (kind == AutomationTaskKind.None)
        {
            return new AutomationSchedulePreviewResult(true, null, null, null);
        }

        if (!_calculator.TryComputeNextRun(kind, schedule, _timeProvider.GetUtcNow(), out var nextRunAtUtc, out var errorCode))
        {
            var resolvedCode = errorCode ?? AutomationErrorCodes.InvalidSchedule;
            return new AutomationSchedulePreviewResult(false, null, resolvedCode, DescribeScheduleError(resolvedCode));
        }

        return new AutomationSchedulePreviewResult(true, nextRunAtUtc, null, null);
    }

    public Task<AutomationTaskRecord?> SetTaskEnabledAsync(
        Guid taskId,
        bool isEnabled,
        CancellationToken cancellationToken = default)
        => _taskService.SetEnabledAsync(taskId, isEnabled, cancellationToken);

    public Task<AutomationRunRecord?> RunTaskNowAsync(
        Guid taskId,
        CancellationToken cancellationToken = default)
        => _scheduler.TryStartManualRunAsync(taskId, cancellationToken);

    public async Task<AutomationRunRecord?> CancelRunAsync(
        Guid runId,
        CancellationToken cancellationToken = default)
    {
        var run = await _runStore.GetAsync(runId, cancellationToken).ConfigureAwait(false);
        if (run is null)
        {
            return null;
        }

        if (run.Status is AutomationRunStatus.Queued or AutomationRunStatus.Running)
        {
            _cancellations.CancelRun(runId);
        }

        return await _runStore.GetAsync(runId, cancellationToken).ConfigureAwait(false) ?? run;
    }

    public Task<AutomationHistoryReclaimResult> DeleteRunAsync(
        Guid runId,
        CancellationToken cancellationToken = default)
        => _taskService.ReclaimHistoryAsync(AutomationHistoryReclaimMode.Run, null, runId, cancellationToken);

    public Task<AutomationHistoryReclaimResult> ClearTaskHistoryAsync(
        Guid taskId,
        CancellationToken cancellationToken = default)
        => _taskService.ReclaimHistoryAsync(AutomationHistoryReclaimMode.TaskHistory, taskId, null, cancellationToken);

    public Task<AutomationHistoryReclaimResult> ClearAllHistoryAsync(
        CancellationToken cancellationToken = default)
        => _taskService.ReclaimHistoryAsync(AutomationHistoryReclaimMode.AllHistory, null, null, cancellationToken);

    public Task<AutomationTaskDeleteResult> DeleteTaskAsync(
        Guid taskId,
        CancellationToken cancellationToken = default)
        => _taskService.DeleteAsync(taskId, cancellationToken);

    public async Task<AutomationSettings> GetSettingsAsync(CancellationToken cancellationToken = default)
        => await _settingsStore.ReadNodeAsync<AutomationSettings>(SettingsNodeName, SettingsJsonOptions, cancellationToken)
            .ConfigureAwait(false) ?? new AutomationSettings();

    public async Task<AutomationSettings> SaveSettingsAsync(
        AutomationSettings settings,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        await _settingsStore.WriteNodeAsync(SettingsNodeName, settings, SettingsJsonOptions, cancellationToken)
            .ConfigureAwait(false);
        return settings;
    }

    public static string DescribeScheduleError(string? errorCode)
        => errorCode == AutomationErrorCodes.IntervalTooShort
            ? $"触发间隔不能小于 {AutomationDefaults.MinimumInterval.TotalMinutes:0} 分钟。"
            : "触发器配置无效。";

    private async Task<AutomationRunTranscriptData?> LoadTranscriptDataAsync(
        AutomationRunRecord run,
        CancellationToken cancellationToken)
    {
        if (run.ConversationId is not Guid conversationId)
        {
            return null;
        }

        var conversation = await _conversations.GetConversationAsync(conversationId, cancellationToken).ConfigureAwait(false);
        if (conversation is null)
        {
            return null;
        }

        var messages = await _conversations.ListMessagesAsync(conversationId, cancellationToken).ConfigureAwait(false);
        if (messages.Count == 0)
        {
            return null;
        }

        var turns = await _turns.ListTurnsAsync(conversationId, cancellationToken).ConfigureAwait(false);
        var toolRuns = await _conversations.ListToolExecutionsAsync(conversationId, cancellationToken).ConfigureAwait(false);
        var compactions = await _compactions.ListAsync(conversationId, cancellationToken).ConfigureAwait(false);
        return new AutomationRunTranscriptData(conversation, messages, turns, toolRuns, compactions);
    }

    private static void AppendRunEvents(
        List<AutomationCalendarEvent> events,
        IReadOnlyList<AutomationRunRecord> runs,
        IReadOnlyDictionary<Guid, AutomationTaskRecord> tasksById,
        DateTimeOffset fromUtc,
        DateTimeOffset toUtc)
    {
        foreach (var run in runs)
        {
            var atUtc = run.CompletedAtUtc ?? run.StartedAtUtc ?? run.CreatedAtUtc;
            if (atUtc < fromUtc || atUtc > toUtc)
            {
                continue;
            }

            events.Add(new AutomationCalendarEvent(
                "run",
                run.TaskId,
                atUtc,
                false,
                tasksById.TryGetValue(run.TaskId, out var task) ? task.Title : "自动化任务",
                RunId: run.Id,
                Status: RunStatusWire(run.Status),
                DurationMs: ComputeDurationMs(run)));
        }
    }

    private bool AppendTaskEvents(
        List<AutomationCalendarEvent> events,
        IReadOnlyList<AutomationTaskRecord> tasks,
        IReadOnlyDictionary<Guid, IReadOnlyList<AutomationRunRecord>> runsByTask,
        DateTimeOffset fromUtc,
        DateTimeOffset toUtc,
        DateTimeOffset now,
        int limit)
    {
        var truncated = false;
        foreach (var task in tasks)
        {
            if (events.Count >= limit)
            {
                truncated = true;
                break;
            }

            if (task.IsEnabled && task.Kind != AutomationTaskKind.None)
            {
                runsByTask.TryGetValue(task.Id, out var taskRuns);
                taskRuns ??= [];

                foreach (var atUtc in _calculator.ProjectOccurrences(task.Kind, task.Schedule, fromUtc, toUtc, limit - events.Count))
                {
                    if (IsOccurrenceAlreadyExecuted(task, atUtc, taskRuns, now))
                    {
                        continue;
                    }

                    events.Add(new AutomationCalendarEvent(
                        "projected",
                        task.Id,
                        atUtc,
                        false,
                        task.Title,
                        TaskKind: TaskKindWire(task.Kind)));
                }

                continue;
            }

            if (task.Kind == AutomationTaskKind.None && task.DueAtUtc is DateTimeOffset due &&
                (due >= fromUtc && due <= toUtc || due < now))
            {
                events.Add(new AutomationCalendarEvent(
                    "todo",
                    task.Id,
                    due,
                    true,
                    task.Title,
                    Status: task.Status == AutomationTaskStatus.Done ? "done" : "open",
                    IsOverdue: task.Status == AutomationTaskStatus.Open && due < now,
                    TaskKind: "none"));
            }
        }

        return truncated;
    }

    private static bool IsOccurrenceAlreadyExecuted(
        AutomationTaskRecord task,
        DateTimeOffset atUtc,
        IReadOnlyList<AutomationRunRecord> taskRuns,
        DateTimeOffset now)
    {
        if (atUtc < task.CreatedAtUtc.AddSeconds(-30))
        {
            return true;
        }

        foreach (var run in taskRuns)
        {
            if (run.ScheduledForUtc is DateTimeOffset scheduled &&
                Math.Abs((scheduled - atUtc).TotalSeconds) < 60)
            {
                return true;
            }

            var runAtUtc = run.CompletedAtUtc ?? run.StartedAtUtc ?? run.CreatedAtUtc;
            if (Math.Abs((runAtUtc - atUtc).TotalSeconds) < 60)
            {
                return true;
            }
        }

        if (task.Kind == AutomationTaskKind.Once)
        {
            if (task.Status == AutomationTaskStatus.Done)
            {
                return true;
            }

            if (taskRuns.Count > 0 && atUtc <= now)
            {
                return true;
            }
        }

        return task.Kind != AutomationTaskKind.Once && atUtc < now.AddMinutes(-5);
    }

    private static long? ComputeDurationMs(AutomationRunRecord run)
        => run.StartedAtUtc is DateTimeOffset started && run.CompletedAtUtc is DateTimeOffset completed
            ? (long)Math.Max(0, (completed - started).TotalMilliseconds)
            : null;

    private static string TaskKindWire(AutomationTaskKind kind)
        => kind switch
        {
            AutomationTaskKind.Once => "once",
            AutomationTaskKind.Daily => "daily",
            AutomationTaskKind.Weekly => "weekly",
            AutomationTaskKind.Monthly => "monthly",
            AutomationTaskKind.Cron => "cron",
            _ => "none"
        };

    private static string RunStatusWire(AutomationRunStatus status)
        => status switch
        {
            AutomationRunStatus.Running => "running",
            AutomationRunStatus.Completed => "completed",
            AutomationRunStatus.Failed => "failed",
            AutomationRunStatus.Cancelled => "cancelled",
            AutomationRunStatus.Interrupted => "interrupted",
            AutomationRunStatus.Skipped => "skipped",
            _ => "queued"
        };
}
