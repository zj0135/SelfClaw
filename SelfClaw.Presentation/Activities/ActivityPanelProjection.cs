using SelfClaw.Application.Subagents.Models;
using SelfClaw.Core.Interfaces;
using SelfClaw.Core.Models;
using SelfClaw.Core.Options;
using SelfClaw.Core.Runtime;
using SelfClaw.Presentation.Transcript;

namespace SelfClaw.Presentation.Activities;

public sealed class ActivityPanelProjection
{
    public const int MaximumPayloadBytes = 256 * 1024;
    public const int MaximumBlocks = 64;

    private const int EnvelopeOverheadBytes = 2048;
    private const int SectionOverheadBytes = 640;
    private const int TaskOverheadBytes = 640;
    private const int DetailOverheadBytes = 1024;
    private const int SegmentOverheadBytes = 320;
    private const int OutcomeOverheadBytes = 256;

    private readonly TranscriptMessageProjector _messages;

    public ActivityPanelProjection(StoragePaths storagePaths, IMediaAssetUriResolver assetUriResolver)
    {
        ArgumentNullException.ThrowIfNull(storagePaths);
        ArgumentNullException.ThrowIfNull(assetUriResolver);
        _messages = new TranscriptMessageProjector(storagePaths, assetUriResolver);
    }

    public ActivityPanelState Build(
        ActivityPanelQuery query,
        SubagentActivityPageSnapshot page,
        SubagentActivitySnapshot? snapshot,
        bool listReset)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(page);

        ActivityPanelDetail? detail = null;
        var detailError = query.TaskId is not null && snapshot is null ? "task-not-found" : null;
        if (snapshot is not null)
        {
            try
            {
                detail = BuildDetail(snapshot, query);
            }
            catch (SubagentActivityReadException exception)
            {
                detailError = exception.Message;
            }
        }

        var section = new ActivityPanelSection(
            page.Counts,
            page.ListVersion,
            listReset ? null : query.Cursor,
            page.NextCursor,
            listReset,
            page.Activities.Select(ToTask).ToArray(),
            query.DetailSelectionId,
            detail,
            detailError,
            SelectedTask: detail is null && snapshot is not null ? ToTask(snapshot.Activity) : null);

        return EnforcePayloadBudget(new ActivityPanelState(query.ParentConversationId, [section]));
    }

    private static ActivityPanelState EnforcePayloadBudget(ActivityPanelState state)
    {
        // Leave headroom for any shell envelope metadata (subscription/revision/correlation) so the
        // bounded state fits within the 256 KiB ceiling regardless of the active UI host.
        for (var maximum = 4096; ; maximum /= 2)
        {
            state = Limit(state, maximum);
            if (EstimatePayloadBytes(state) <= MaximumPayloadBytes - EnvelopeOverheadBytes)
            {
                return state;
            }

            if (maximum == 0)
            {
                throw new InvalidOperationException("activity-payload-too-large");
            }
        }
    }

    private ActivityPanelDetail BuildDetail(SubagentActivitySnapshot snapshot, ActivityPanelQuery query)
    {
        var detail = snapshot.Content;
        if (query.ContentVersion is string expected && expected != detail.ContentVersion)
        {
            throw new SubagentActivityReadException("content-changed");
        }

        _messages.PruneToolSegmentCache(detail.ToolRuns);
        var message = detail.Message is null
            ? null
            : _messages.Build(
                detail.Message,
                detail.Turn ?? throw new InvalidOperationException("Activity output has no turn."),
                detail.ToolRuns);
        var outcome = message is null && detail.Turn is not null
            ? _messages.BuildTurnOutcome(detail.Turn).TurnOutcome
            : null;
        var placed = message?.Segments ?? [];
        var unplaced = detail.UnplacedToolRuns.Select(TranscriptToolRunPresenter.BuildToolSegment).ToArray();
        var total = placed.Count + unplaced.Length;
        var offset = query.BlockOffset ?? Math.Max(0, total - MaximumBlocks);
        if (offset < 0 || offset > total)
        {
            throw new SubagentActivityReadException("invalid-block-offset");
        }

        var window = placed.Concat(unplaced).Skip(offset).Take(MaximumBlocks).ToArray();
        var placedCount = Math.Clamp(placed.Count - offset, 0, window.Length);
        return new ActivityPanelDetail(
            snapshot.Activity.Task.TaskId,
            ToTask(snapshot.Activity),
            detail.TaskText,
            detail.ContentVersion,
            snapshot.ContentOrigin,
            detail.HistoryCompleteness.ToString().ToLowerInvariant(),
            offset,
            total,
            offset > 0 ? Math.Max(0, offset - MaximumBlocks) : null,
            offset + window.Length < total ? offset + window.Length : null,
            message is null ? null : message with { Segments = window.Take(placedCount).ToArray(), Attachments = null },
            outcome,
            window.Skip(placedCount).ToArray());
    }

    private static ActivityPanelState Limit(ActivityPanelState state, int maximum)
    {
        var section = state.Sections[0];
        var detail = section.Detail;
        if (detail is not null)
        {
            var segments = (detail.Message?.Segments ?? []).Select(segment => LimitSegment(segment, maximum)).ToArray();
            var tools = detail.UnplacedTools.Select(segment => LimitSegment(segment, maximum)).ToArray();
            var taskText = Clip(detail.TaskText, Math.Min(maximum, 2048));
            detail = detail with
            {
                Task = LimitTask(detail.Task, maximum),
                TaskText = taskText,
                Message = detail.Message is null
                    ? null
                    : detail.Message with
                    {
                        Segments = segments,
                        TurnOutcome = LimitOutcome(detail.Message.TurnOutcome, maximum)
                    },
                TurnOutcome = LimitOutcome(detail.TurnOutcome, maximum),
                UnplacedTools = tools
            };
        }

        return state with
        {
            Sections =
            [
                section with
                {
                    Tasks = section.Tasks.Select(task => LimitTask(task, maximum)).ToArray(),
                    Detail = detail,
                    SelectedTask = section.SelectedTask is null ? null : LimitTask(section.SelectedTask, maximum)
                }
            ]
        };
    }

    private static TranscriptTurnOutcome? LimitOutcome(TranscriptTurnOutcome? outcome, int maximum)
        => outcome is null ? null : outcome with { ErrorMessage = ClipNullable(outcome.ErrorMessage, maximum) };

    private static TranscriptRenderSegment LimitSegment(TranscriptRenderSegment segment, int maximum)
        => segment with
        {
            Markdown = Clip(segment.Markdown, maximum),
            DetailText = ClipNullable(segment.DetailText, maximum),
            Text = ClipNullable(segment.Text, 160),
            ToolName = ClipNullable(segment.ToolName, 160),
            SourceId = ClipNullable(segment.SourceId, 160),
            DisplayName = ClipNullable(segment.DisplayName, 160)
        };

    private static ActivityPanelTask LimitTask(ActivityPanelTask task, int maximum)
    {
        var previewLimit = Math.Min(maximum, 256);
        var errorLimit = Math.Min(maximum, 512);
        return task with
        {
            SubagentId = Clip(task.SubagentId, 80),
            SubagentName = Clip(task.SubagentName, 80),
            TaskPreview = Clip(task.TaskPreview, previewLimit),
            ModelDisplayName = ClipNullable(task.ModelDisplayName, 160),
            ErrorCode = ClipNullable(task.ErrorCode, 128),
            ErrorMessage = ClipNullable(task.ErrorMessage, errorLimit),
            DeliveryError = ClipNullable(task.DeliveryError, errorLimit),
            RecordingError = ClipNullable(task.RecordingError, errorLimit),
            MetadataTruncated = task.MetadataTruncated
                || task.TaskPreview.Length > previewLimit
                || task.ErrorMessage?.Length > errorLimit
                || task.DeliveryError?.Length > errorLimit
                || task.RecordingError?.Length > errorLimit
        };
    }

    private static ActivityPanelTask ToTask(SubagentTaskActivity activity)
    {
        var task = activity.Task;
        return new ActivityPanelTask(
            task.TaskId,
            task.ParentTurnId,
            task.SubagentId,
            task.SubagentName,
            task.TaskPreview,
            task.Attempt,
            task.Status.ToString().ToLowerInvariant(),
            activity.Phase,
            task.CancelRequestedAtUtc is not null,
            activity.PendingApprovalCount,
            task.CancelRequestedAtUtc is null && task.Status is SubagentTaskStatus.Queued or SubagentTaskStatus.Running,
            task.QueuedAtUtc,
            task.StartedAtUtc,
            task.CompletedAtUtc,
            task.ModelDisplayName,
            task.InputTokens,
            task.OutputTokens,
            task.ErrorCode,
            task.ErrorMessage,
            task.DeliveryStatus?.ToString().ToLowerInvariant() ?? "none",
            task.DeliveryAttemptCount,
            task.DeliveryError,
            activity.RecordingError,
            false);
    }

    private static int EstimatePayloadBytes(ActivityPanelState state)
    {
        var total = 256 + MeasureTextBytes(state.StateError);
        foreach (var section in state.Sections)
        {
            total += SectionOverheadBytes
                + MeasureTextBytes(section.Cursor)
                + MeasureTextBytes(section.NextCursor)
                + MeasureTextBytes(section.DetailError);
            foreach (var task in section.Tasks)
            {
                total += EstimateTaskBytes(task);
            }

            if (section.SelectedTask is { } selectedTask)
            {
                total += EstimateTaskBytes(selectedTask);
            }

            if (section.Detail is { } detail)
            {
                total += EstimateDetailBytes(detail);
            }
        }

        return total;
    }

    private static int EstimateDetailBytes(ActivityPanelDetail detail)
    {
        var total = DetailOverheadBytes
            + EstimateTaskBytes(detail.Task)
            + MeasureTextBytes(detail.TaskText)
            + MeasureTextBytes(detail.ContentVersion)
            + MeasureTextBytes(detail.ContentOrigin)
            + MeasureTextBytes(detail.HistoryCompleteness)
            + EstimateOutcomeBytes(detail.TurnOutcome);
        if (detail.Message is { } message)
        {
            total += 512
                + MeasureTextBytes(message.Id)
                + MeasureTextBytes(message.Role)
                + MeasureTextBytes(message.Status)
                + MeasureTextBytes(message.Timestamp)
                + EstimateOutcomeBytes(message.TurnOutcome);
            foreach (var segment in message.Segments)
            {
                total += EstimateSegmentBytes(segment);
            }
        }

        foreach (var tool in detail.UnplacedTools)
        {
            total += EstimateSegmentBytes(tool);
        }

        return total;
    }

    private static int EstimateTaskBytes(ActivityPanelTask task)
        => TaskOverheadBytes
            + MeasureTextBytes(task.SubagentId)
            + MeasureTextBytes(task.SubagentName)
            + MeasureTextBytes(task.TaskPreview)
            + MeasureTextBytes(task.Status)
            + MeasureTextBytes(task.Phase)
            + MeasureTextBytes(task.ModelDisplayName)
            + MeasureTextBytes(task.ErrorCode)
            + MeasureTextBytes(task.ErrorMessage)
            + MeasureTextBytes(task.DeliveryStatus)
            + MeasureTextBytes(task.DeliveryError)
            + MeasureTextBytes(task.RecordingError);

    private static int EstimateSegmentBytes(TranscriptRenderSegment segment)
        => SegmentOverheadBytes
            + MeasureTextBytes(segment.SegmentId)
            + MeasureTextBytes(segment.Kind)
            + MeasureTextBytes(segment.Markdown)
            + MeasureTextBytes(segment.DetailText)
            + MeasureTextBytes(segment.Text)
            + MeasureTextBytes(segment.ToolName)
            + MeasureTextBytes(segment.SourceKind)
            + MeasureTextBytes(segment.SourceId)
            + MeasureTextBytes(segment.DisplayName)
            + MeasureTextBytes(segment.Status)
            + MeasureTextBytes(segment.DurationText);

    private static int EstimateOutcomeBytes(TranscriptTurnOutcome? outcome)
        => outcome is null
            ? 0
            : OutcomeOverheadBytes
                + MeasureTextBytes(outcome.TurnId)
                + MeasureTextBytes(outcome.Status)
                + MeasureTextBytes(outcome.ErrorMessage);

    private static int MeasureTextBytes(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return 0;
        }

        var bytes = 0;
        foreach (var character in value)
        {
            bytes += character switch
            {
                '\b' or '\f' or '\n' or '\r' or '\t' or '"' or '\\' => 2,
                < (char)0x20 or '<' or '>' or '&' or '\'' or '+' or >= (char)0x80 => 6,
                _ => 1
            };
        }

        return bytes;
    }

    private static string? ClipNullable(string? value, int maximum) => value is null ? null : Clip(value, maximum);

    private static string Clip(string value, int maximum)
    {
        if (value.Length <= maximum) return value;
        if (maximum > 0 && char.IsHighSurrogate(value[maximum - 1]) && char.IsLowSurrogate(value[maximum])) maximum--;
        return value[..maximum];
    }
}
