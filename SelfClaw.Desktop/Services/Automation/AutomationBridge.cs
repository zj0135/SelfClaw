using System.Text.Json;
using Microsoft.Extensions.Logging;
using SelfClaw.Application.Automation;
using SelfClaw.Core.Interfaces;
using SelfClaw.Core.Models;
using SelfClaw.Core.Options;
using SelfClaw.Core.Runtime;
using SelfClaw.Desktop.Services.Transcript;
using SelfClaw.Desktop.Services.Transcript.Views;
using SelfClaw.Desktop.Services.WebView;

namespace SelfClaw.Desktop.Services.Automation;

/// <summary>
/// Thin WebView protocol adapter for <c>automation/*</c>. Business orchestration lives in
/// <see cref="AutomationWorkbenchService"/>; history transcript projection stays here until Phase 5a
/// introduces <c>ITranscriptProjectionFactory</c>.
/// </summary>
internal sealed class AutomationBridge : IDisposable
{
    private const string MessagePrefix = "automation/";

    private readonly AutomationWorkbenchService _workbench;
    private readonly TranscriptProjection _transcriptProjection;
    private readonly WebViewHostChannel _channel;
    private readonly IUiDispatcher _dispatcher;
    private readonly ILogger<AutomationBridge> _logger;
    private bool _disposed;

    public AutomationBridge(
        AutomationWorkbenchService workbench,
        StoragePaths storagePaths,
        WebViewHostChannel channel,
        IUiDispatcher dispatcher,
        ILogger<AutomationBridge> logger)
    {
        ArgumentNullException.ThrowIfNull(workbench);
        ArgumentNullException.ThrowIfNull(storagePaths);
        ArgumentNullException.ThrowIfNull(channel);
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(logger);

        _workbench = workbench;
        _transcriptProjection = new TranscriptProjection(storagePaths);
        _channel = channel;
        _dispatcher = dispatcher;
        _logger = logger;
        _workbench.Changed += OnChanged;
    }

    public void Dispose()
    {
        _disposed = true;
        _workbench.Changed -= OnChanged;
    }

    public async Task<object?> TryHandleAsync(
        string type,
        JsonElement payload,
        CancellationToken cancellationToken = default)
    {
        if (!type.StartsWith(MessagePrefix, StringComparison.Ordinal))
        {
            return null;
        }

        var requestId = ReadOptionalString(payload, "requestId");
        try
        {
            return type switch
            {
                "automation/list-tasks" => await ListTasksAsync(type, requestId, cancellationToken).ConfigureAwait(false),
                "automation/list-calendar" => await ListCalendarAsync(type, requestId, payload, cancellationToken).ConfigureAwait(false),
                "automation/list-runs" => await ListRunsAsync(type, requestId, payload, cancellationToken).ConfigureAwait(false),
                "automation/get-run" => await GetRunAsync(type, requestId, payload, cancellationToken).ConfigureAwait(false),
                "automation/save-task" => await SaveTaskAsync(type, requestId, payload, cancellationToken).ConfigureAwait(false),
                "automation/preview-schedule" => PreviewSchedule(type, requestId, payload),
                "automation/set-task-enabled" => await SetTaskEnabledAsync(type, requestId, payload, cancellationToken).ConfigureAwait(false),
                "automation/run-task-now" => await RunTaskNowAsync(type, requestId, payload, cancellationToken).ConfigureAwait(false),
                "automation/cancel-run" => await CancelRunAsync(type, requestId, payload, cancellationToken).ConfigureAwait(false),
                "automation/delete-run" => await DeleteRunAsync(type, requestId, payload, cancellationToken).ConfigureAwait(false),
                "automation/clear-task-history" => await ClearTaskHistoryAsync(type, requestId, payload, cancellationToken).ConfigureAwait(false),
                "automation/clear-history" => await ClearHistoryAsync(type, requestId, cancellationToken).ConfigureAwait(false),
                "automation/delete-task" => await DeleteTaskAsync(type, requestId, payload, cancellationToken).ConfigureAwait(false),
                "automation/get-settings" => await GetSettingsAsync(type, requestId, cancellationToken).ConfigureAwait(false),
                "automation/set-settings" => await SetSettingsAsync(type, requestId, payload, cancellationToken).ConfigureAwait(false),
                _ => Failure(type, requestId, "Unsupported", $"Unsupported automation message '{type}'.")
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Automation bridge message {Type} failed.", type);
            return Failure(type, requestId, "OperationFailed", exception.Message);
        }
    }

    private void OnChanged(string reason, Guid? taskId, Guid? runId)
    {
        if (_disposed || _dispatcher.IsShuttingDown)
        {
            return;
        }

        if (!_dispatcher.CheckAccess())
        {
            _dispatcher.Post(() => OnChanged(reason, taskId, runId));
            return;
        }

        _channel.PostPush(new
        {
            type = "automation/changed",
            reason,
            taskId = taskId?.ToString("D"),
            runId = runId?.ToString("D")
        });
    }

    private async Task<object> ListTasksAsync(string type, string? requestId, CancellationToken cancellationToken)
    {
        var result = await _workbench.ListTasksAsync(cancellationToken).ConfigureAwait(false);
        return new
        {
            type,
            requestId,
            ok = true,
            tasks = result.Tasks.Select(item => ToTask(item.Task, item.HistoryBytes)).ToArray(),
            historyBytes = result.HistoryBytes
        };
    }

    private async Task<object> ListCalendarAsync(
        string type,
        string? requestId,
        JsonElement payload,
        CancellationToken cancellationToken)
    {
        if (!TryReadUtc(payload, "fromUtc", out var fromUtc) || !TryReadUtc(payload, "toUtc", out var toUtc) || toUtc <= fromUtc)
        {
            return Failure(type, requestId, AutomationErrorCodes.InvalidSchedule, "A valid fromUtc/toUtc range is required.");
        }

        var result = await _workbench.ListCalendarAsync(fromUtc, toUtc, cancellationToken).ConfigureAwait(false);
        return new { type, requestId, ok = true, events = result.Events, truncated = result.Truncated };
    }

    private async Task<object> ListRunsAsync(
        string type,
        string? requestId,
        JsonElement payload,
        CancellationToken cancellationToken)
    {
        var taskId = ReadOptionalGuid(payload, "taskId");
        var statusWire = ReadOptionalString(payload, "status");
        var limit = ReadOptionalInt32(payload, "limit");

        AutomationRunStatus? status = null;
        if (statusWire is not null)
        {
            if (!TryParseRunStatus(statusWire, out var parsed))
            {
                return new { type, requestId, ok = true, runs = Array.Empty<object>() };
            }

            status = parsed;
        }

        var runs = await _workbench.ListRunsAsync(taskId, status, limit, cancellationToken).ConfigureAwait(false);
        return new { type, requestId, ok = true, runs = runs.Select(ToRun).ToArray() };
    }

    private async Task<object> GetRunAsync(
        string type,
        string? requestId,
        JsonElement payload,
        CancellationToken cancellationToken)
    {
        if (ReadOptionalGuid(payload, "runId") is not Guid runId)
        {
            return Failure(type, requestId, AutomationErrorCodes.UnknownRun, "runId is required.");
        }

        var detail = await _workbench.GetRunDetailAsync(runId, cancellationToken).ConfigureAwait(false);
        if (detail is null)
        {
            return Failure(type, requestId, AutomationErrorCodes.UnknownRun, "The automation run no longer exists.");
        }

        return new
        {
            type,
            requestId,
            ok = true,
            run = ToRun(detail.Run),
            task = detail.Task is null ? null : ToTask(detail.Task),
            transcript = ProjectTranscript(detail.TranscriptData),
            usage = ToUsage(detail.Usage)
        };
    }

    private async Task<object> SaveTaskAsync(
        string type,
        string? requestId,
        JsonElement payload,
        CancellationToken cancellationToken)
    {
        if (!payload.TryGetProperty("task", out var element) || element.ValueKind != JsonValueKind.Object)
        {
            return Failure(type, requestId, "InvalidTask", "task is required.");
        }

        var hasModelProfileId = element.TryGetProperty("modelProfileId", out _);
        var hasWorkspaceRootId = element.TryGetProperty("workspaceRootId", out _);
        var command = new AutomationTaskUpsertCommand(
            ReadOptionalGuid(element, "id"),
            ReadOptionalString(element, "title"),
            ReadOptionalString(element, "notes"),
            ReadTaskKind(element),
            ReadSchedule(element),
            ReadOptionalString(element, "prompt"),
            ReadOptionalString(element, "instructions"),
            ReadOptionalString(element, "toolPolicy"),
            ReadStringArray(element, "pluginIds"),
            ReadStringArray(element, "skillIds"),
            ReadStringArray(element, "mcpServerIds"),
            hasModelProfileId,
            hasModelProfileId ? ReadOptionalGuid(element, "modelProfileId") : null,
            hasWorkspaceRootId,
            hasWorkspaceRootId ? ReadOptionalGuid(element, "workspaceRootId") : null,
            ReadTaskStatus(element),
            ReadOptionalUtc(element, "completedAtUtc"),
            ReadOptionalUtc(element, "dueAtUtc"),
            ReadOptionalBoolean(element, "isEnabled"));

        var result = await _workbench.SaveTaskAsync(command, cancellationToken).ConfigureAwait(false);
        if (result.Task is not { } saved)
        {
            return Failure(
                type,
                requestId,
                result.ErrorCode ?? AutomationErrorCodes.InvalidSchedule,
                result.ErrorMessage ?? AutomationWorkbenchService.DescribeScheduleError(result.ErrorCode));
        }

        return new
        {
            type,
            requestId,
            ok = true,
            task = ToTask(saved),
            nextRunAtUtc = saved.NextRunAtUtc?.ToString("O")
        };
    }

    private object PreviewSchedule(string type, string? requestId, JsonElement payload)
    {
        var result = _workbench.PreviewSchedule(ReadTaskKind(payload), ReadSchedule(payload));
        return result.Ok
            ? new { type, requestId, ok = true, nextRunAtUtc = result.NextRunAtUtc?.ToString("O") }
            : Failure(type, requestId, result.ErrorCode ?? AutomationErrorCodes.InvalidSchedule, result.ErrorMessage ?? "触发器配置无效。");
    }

    private async Task<object> SetTaskEnabledAsync(
        string type,
        string? requestId,
        JsonElement payload,
        CancellationToken cancellationToken)
    {
        if (ReadOptionalGuid(payload, "taskId") is not Guid taskId)
        {
            return Failure(type, requestId, AutomationErrorCodes.UnknownTask, "taskId is required.");
        }

        var isEnabled = ReadRequiredBoolean(payload, "isEnabled");
        var saved = await _workbench.SetTaskEnabledAsync(taskId, isEnabled, cancellationToken).ConfigureAwait(false);
        if (saved is null)
        {
            return Failure(type, requestId, AutomationErrorCodes.UnknownTask, "The automation task no longer exists.");
        }

        return new { type, requestId, ok = true, task = ToTask(saved) };
    }

    private async Task<object> RunTaskNowAsync(
        string type,
        string? requestId,
        JsonElement payload,
        CancellationToken cancellationToken)
    {
        if (ReadOptionalGuid(payload, "taskId") is not Guid taskId)
        {
            return Failure(type, requestId, AutomationErrorCodes.UnknownTask, "taskId is required.");
        }

        var run = await _workbench.RunTaskNowAsync(taskId, cancellationToken).ConfigureAwait(false);
        if (run is null)
        {
            return Failure(type, requestId, AutomationErrorCodes.UnknownTask, "该任务不存在或没有提示词。");
        }

        if (run.Status == AutomationRunStatus.Skipped)
        {
            return Failure(type, requestId, AutomationErrorCodes.RunConflict, "该任务已有正在进行的运行。");
        }

        return new { type, requestId, ok = true, runId = run.Id.ToString("D"), run = ToRun(run) };
    }

    private async Task<object> CancelRunAsync(
        string type,
        string? requestId,
        JsonElement payload,
        CancellationToken cancellationToken)
    {
        if (ReadOptionalGuid(payload, "runId") is not Guid runId)
        {
            return Failure(type, requestId, AutomationErrorCodes.UnknownRun, "runId is required.");
        }

        var current = await _workbench.CancelRunAsync(runId, cancellationToken).ConfigureAwait(false);
        if (current is null)
        {
            return Failure(type, requestId, AutomationErrorCodes.UnknownRun, "The automation run no longer exists.");
        }

        return new { type, requestId, ok = true, run = ToRun(current) };
    }

    private async Task<object> DeleteRunAsync(
        string type,
        string? requestId,
        JsonElement payload,
        CancellationToken cancellationToken)
    {
        if (ReadOptionalGuid(payload, "runId") is not Guid runId)
        {
            return Failure(type, requestId, AutomationErrorCodes.UnknownRun, "runId is required.");
        }

        var result = await _workbench.DeleteRunAsync(runId, cancellationToken).ConfigureAwait(false);
        return ReclaimResponse(type, requestId, result);
    }

    private async Task<object> ClearTaskHistoryAsync(
        string type,
        string? requestId,
        JsonElement payload,
        CancellationToken cancellationToken)
    {
        if (ReadOptionalGuid(payload, "taskId") is not Guid taskId)
        {
            return Failure(type, requestId, AutomationErrorCodes.UnknownTask, "taskId is required.");
        }

        var result = await _workbench.ClearTaskHistoryAsync(taskId, cancellationToken).ConfigureAwait(false);
        return ReclaimResponse(type, requestId, result);
    }

    private async Task<object> ClearHistoryAsync(string type, string? requestId, CancellationToken cancellationToken)
    {
        var result = await _workbench.ClearAllHistoryAsync(cancellationToken).ConfigureAwait(false);
        return ReclaimResponse(type, requestId, result);
    }

    private async Task<object> DeleteTaskAsync(
        string type,
        string? requestId,
        JsonElement payload,
        CancellationToken cancellationToken)
    {
        if (ReadOptionalGuid(payload, "taskId") is not Guid taskId)
        {
            return Failure(type, requestId, AutomationErrorCodes.UnknownTask, "taskId is required.");
        }

        var result = await _workbench.DeleteTaskAsync(taskId, cancellationToken).ConfigureAwait(false);
        return result.Deleted
            ? new { type, requestId, ok = true }
            : Failure(type, requestId, result.ErrorCode ?? AutomationErrorCodes.UnknownTask, result.ErrorMessage ?? "删除任务失败。");
    }

    private async Task<object> GetSettingsAsync(string type, string? requestId, CancellationToken cancellationToken)
    {
        var settings = await _workbench.GetSettingsAsync(cancellationToken).ConfigureAwait(false);
        return new { type, requestId, ok = true, settings = ToSettings(settings) };
    }

    private async Task<object> SetSettingsAsync(
        string type,
        string? requestId,
        JsonElement payload,
        CancellationToken cancellationToken)
    {
        var settings = await _workbench
            .SaveSettingsAsync(new AutomationSettings(ReadOptionalBoolean(payload, "notifyOnSuccess") ?? false), cancellationToken)
            .ConfigureAwait(false);
        return new { type, requestId, ok = true, settings = ToSettings(settings) };
    }

    private object ProjectTranscript(AutomationRunTranscriptData? transcriptData)
    {
        if (transcriptData is null)
        {
            return new { items = Array.Empty<TranscriptRenderItem>() };
        }

        _transcriptProjection.Invalidate();
        var state = _transcriptProjection.Build(new TranscriptProjectionRequest(
            transcriptData.Messages,
            transcriptData.Turns,
            transcriptData.ToolRuns,
            [transcriptData.Conversation],
            [],
            transcriptData.Conversation.Id,
            AutoScroll: false,
            IsBusy: false,
            ActivityText: null,
            AgentMode: "direct",
            SelectedAgentId: string.Empty,
            SelectedAgentName: string.Empty,
            CapabilityRevision: 0,
            ToolPermissionMode: "fullAccess",
            Compactions: transcriptData.Compactions));
        return new { items = state?.Items ?? [] };
    }

    private static object ReclaimResponse(string type, string? requestId, AutomationHistoryReclaimResult result)
        => result.ErrorCode is null
            ? new { type, requestId, ok = true, deleted = result.DeletedRuns }
            : new { type, requestId, ok = false, deleted = result.DeletedRuns, errorCode = result.ErrorCode, errorMessage = result.ErrorMessage };

    private static object Failure(string type, string? requestId, string errorCode, string errorMessage)
        => new { type, requestId, ok = false, errorCode, errorMessage };

    private static object ToTask(AutomationTaskRecord task, long historyBytes = 0)
        => new
        {
            id = task.Id.ToString("D"),
            title = task.Title,
            notes = task.Notes,
            kind = TaskKindWire(task.Kind),
            schedule = task.Schedule is null ? null : ToSchedule(task.Schedule),
            nextRunAtUtc = task.NextRunAtUtc?.ToString("O"),
            prompt = task.Prompt,
            instructions = task.Instructions,
            toolPolicy = task.ToolPolicy,
            pluginIds = task.PluginIds,
            skillIds = task.SkillIds,
            mcpServerIds = task.McpServerIds,
            modelProfileId = task.ModelProfileId?.ToString("D"),
            workspaceRootId = task.WorkspaceRootId?.ToString("D"),
            toolPermissionMode = task.ToolPermissionMode == ToolPermissionMode.FullAccess ? "fullAccess" : "requireApproval",
            status = task.Status == AutomationTaskStatus.Done ? "done" : "open",
            completedAtUtc = task.CompletedAtUtc?.ToString("O"),
            dueAtUtc = task.DueAtUtc?.ToString("O"),
            isEnabled = task.IsEnabled,
            lastRunAtUtc = task.LastRunAtUtc?.ToString("O"),
            lastRunStatus = task.LastRunStatus is AutomationRunStatus status ? RunStatusWire(status) : null,
            createdAtUtc = task.CreatedAtUtc.ToString("O"),
            updatedAtUtc = task.UpdatedAtUtc.ToString("O"),
            historyBytes
        };

    private static object ToRun(AutomationRunRecord run)
        => new
        {
            id = run.Id.ToString("D"),
            taskId = run.TaskId.ToString("D"),
            conversationId = run.ConversationId?.ToString("D"),
            trigger = run.Trigger switch
            {
                AutomationRunTrigger.Manual => "manual",
                AutomationRunTrigger.CatchUp => "catchUp",
                _ => "scheduled"
            },
            scheduledForUtc = run.ScheduledForUtc?.ToString("O"),
            status = RunStatusWire(run.Status),
            skipReason = run.SkipReason switch
            {
                AutomationRunSkipReason.Overlap => "overlap",
                AutomationRunSkipReason.Stale => "stale",
                _ => null
            },
            attempt = run.Attempt,
            modelProfileId = run.ModelProfileId?.ToString("D"),
            workspaceRootId = run.WorkspaceRootId?.ToString("D"),
            workspacePathSnapshot = run.WorkspacePathSnapshot,
            startedAtUtc = run.StartedAtUtc?.ToString("O"),
            completedAtUtc = run.CompletedAtUtc?.ToString("O"),
            errorCode = run.ErrorCode,
            errorMessage = run.ErrorMessage,
            createdAtUtc = run.CreatedAtUtc.ToString("O"),
            durationMs = DurationMs(run)
        };

    private static object ToSettings(AutomationSettings settings)
        => new { notifyOnSuccess = settings.NotifyOnSuccess };

    private static object? ToUsage(UsageReport? usage)
        => usage is null
            ? null
            : new
            {
                inputTokens = usage.Totals.InputTokens,
                outputTokens = usage.Totals.OutputTokens,
                totalTokens = usage.Totals.TotalTokens,
                costUsdMicros = usage.Totals.CostUsdMicros,
                turnCount = usage.Totals.TurnCount
            };

    private static object ToSchedule(AutomationScheduleSpec schedule)
        => new
        {
            version = schedule.Version,
            time = schedule.Time,
            weekdays = schedule.Weekdays,
            dayOfMonth = schedule.DayOfMonth,
            runAtUtc = schedule.RunAtUtc?.ToString("O"),
            cron = schedule.Cron
        };

    private static long? DurationMs(AutomationRunRecord run)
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

    private static bool TryParseRunStatus(string value, out AutomationRunStatus status)
    {
        switch (value)
        {
            case "queued":
                status = AutomationRunStatus.Queued;
                return true;
            case "running":
                status = AutomationRunStatus.Running;
                return true;
            case "completed":
                status = AutomationRunStatus.Completed;
                return true;
            case "failed":
                status = AutomationRunStatus.Failed;
                return true;
            case "cancelled":
                status = AutomationRunStatus.Cancelled;
                return true;
            case "interrupted":
                status = AutomationRunStatus.Interrupted;
                return true;
            case "skipped":
                status = AutomationRunStatus.Skipped;
                return true;
            default:
                status = default;
                return false;
        }
    }

    private static AutomationTaskKind ReadTaskKind(JsonElement element)
        => ReadOptionalString(element, "kind")?.Trim().ToLowerInvariant() switch
        {
            null or "" or "none" => AutomationTaskKind.None,
            "once" => AutomationTaskKind.Once,
            "daily" => AutomationTaskKind.Daily,
            "weekly" => AutomationTaskKind.Weekly,
            "monthly" => AutomationTaskKind.Monthly,
            "cron" => AutomationTaskKind.Cron,
            _ => throw new ArgumentException("Property 'kind' has an unsupported value.")
        };

    private static AutomationTaskStatus? ReadTaskStatus(JsonElement element)
        => ReadOptionalString(element, "status")?.Trim().ToLowerInvariant() switch
        {
            null => null,
            "open" => AutomationTaskStatus.Open,
            "done" => AutomationTaskStatus.Done,
            _ => throw new ArgumentException("Property 'status' has an unsupported value.")
        };

    private static AutomationScheduleSpec? ReadSchedule(JsonElement element)
    {
        if (!element.TryGetProperty("schedule", out var schedule) || schedule.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        return new AutomationScheduleSpec(
            ReadOptionalInt32(schedule, "version") ?? 1,
            ReadOptionalString(schedule, "time"),
            ReadInt32Array(schedule, "weekdays"),
            ReadOptionalInt32(schedule, "dayOfMonth"),
            ReadOptionalUtc(schedule, "runAtUtc"),
            ReadOptionalString(schedule, "cron"));
    }

    private static string? ReadOptionalString(JsonElement payload, string propertyName)
    {
        if (!payload.TryGetProperty(propertyName, out var element) || element.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        var value = element.GetString();
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    private static Guid? ReadOptionalGuid(JsonElement payload, string propertyName)
    {
        var value = ReadOptionalString(payload, propertyName);
        return Guid.TryParse(value, out var guid) && guid != Guid.Empty ? guid : null;
    }

    private static bool? ReadOptionalBoolean(JsonElement payload, string propertyName)
    {
        if (!payload.TryGetProperty(propertyName, out var element) || element.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        return element.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? element.GetBoolean()
            : throw new ArgumentException($"Property '{propertyName}' must be a boolean.");
    }

    private static bool ReadRequiredBoolean(JsonElement payload, string propertyName)
        => ReadOptionalBoolean(payload, propertyName)
            ?? throw new ArgumentException($"Boolean property '{propertyName}' is required.");

    private static int? ReadOptionalInt32(JsonElement payload, string propertyName)
    {
        if (!payload.TryGetProperty(propertyName, out var element) || element.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        return element.TryGetInt32(out var value)
            ? value
            : throw new ArgumentException($"Property '{propertyName}' must be an integer.");
    }

    private static IReadOnlyList<int>? ReadInt32Array(JsonElement payload, string propertyName)
    {
        if (!payload.TryGetProperty(propertyName, out var element) || element.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (element.ValueKind != JsonValueKind.Array)
        {
            throw new ArgumentException($"Property '{propertyName}' must be an array.");
        }

        return element.EnumerateArray().Select(item =>
            item.TryGetInt32(out var value)
                ? value
                : throw new ArgumentException($"Property '{propertyName}' must contain only integers.")).ToArray();
    }

    private static IReadOnlyList<string>? ReadStringArray(JsonElement payload, string propertyName)
    {
        if (!payload.TryGetProperty(propertyName, out var element) || element.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (element.ValueKind != JsonValueKind.Array)
        {
            throw new ArgumentException($"Property '{propertyName}' must be an array.");
        }

        return element.EnumerateArray().Select(item =>
            item.ValueKind == JsonValueKind.String
                ? item.GetString() ?? string.Empty
                : throw new ArgumentException($"Property '{propertyName}' must contain only strings.")).ToArray();
    }

    private static DateTimeOffset? ReadOptionalUtc(JsonElement payload, string propertyName)
    {
        var value = ReadOptionalString(payload, propertyName);
        return value is null || !DateTimeOffset.TryParse(value, out var parsed) ? null : parsed.ToUniversalTime();
    }

    private static bool TryReadUtc(JsonElement payload, string propertyName, out DateTimeOffset value)
    {
        var parsed = ReadOptionalUtc(payload, propertyName);
        value = parsed ?? default;
        return parsed is not null;
    }
}
