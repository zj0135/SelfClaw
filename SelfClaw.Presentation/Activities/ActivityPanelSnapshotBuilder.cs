using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SelfClaw.Application.Subagents;
using SelfClaw.Application.Subagents.Models;
using SelfClaw.Core.Models;
using SelfClaw.Core.Runtime;

namespace SelfClaw.Presentation.Activities;

public sealed class ActivityPanelSnapshotBuilder : IDisposable
{
    private readonly SubagentActivityService _activity;
    private readonly ActivityPanelProjection _projection;
    private readonly ILogger<ActivityPanelSnapshotBuilder> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private long _captureSequence;
    private int _disposed;

    public ActivityPanelSnapshotBuilder(
        SubagentActivityService activity,
        ActivityPanelProjection projection,
        ILogger<ActivityPanelSnapshotBuilder>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(activity);
        ArgumentNullException.ThrowIfNull(projection);
        _activity = activity;
        _projection = projection;
        _logger = logger ?? NullLogger<ActivityPanelSnapshotBuilder>.Instance;
    }

    public async Task<ActivityPanelState> BuildAsync(ActivityPanelQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var state = await CaptureAsync(query, cancellationToken).ConfigureAwait(false);
            return state with { CaptureSequence = ++_captureSequence };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Activity read failed. ParentConversationId={ParentConversationId}", query.ParentConversationId);
            return new ActivityPanelState(
                query.ParentConversationId,
                [],
                StateError: exception.Message,
                CaptureSequence: ++_captureSequence);
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            _gate.Dispose();
        }
    }

    private async Task<ActivityPanelState> CaptureAsync(ActivityPanelQuery query, CancellationToken cancellationToken)
    {
        if (query.ParentConversationId is not Guid parent)
        {
            return new ActivityPanelState(null, []);
        }

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var revision = _activity.PersistenceRevision;
            var (page, reset) = await ReadPageAsync(query, parent, cancellationToken).ConfigureAwait(false);
            var detail = query.TaskId is Guid task
                ? await _activity.GetDetailAsync(parent, task, cancellationToken: cancellationToken).ConfigureAwait(false)
                : null;
            if (revision != _activity.PersistenceRevision)
            {
                continue;
            }

            return _projection.Build(query, page, detail, reset);
        }
    }

    private async Task<(SubagentActivityPageSnapshot Page, bool Reset)> ReadPageAsync(
        ActivityPanelQuery query,
        Guid parent,
        CancellationToken cancellationToken)
    {
        try
        {
            return (await _activity.ListAsync(
                new SubagentActivityQuery(parent, Cursor: query.Cursor),
                cancellationToken: cancellationToken).ConfigureAwait(false), false);
        }
        catch (SubagentActivityReadException exception) when (query.Cursor is not null && exception.Message == "task-list-changed")
        {
            return (await _activity.ListAsync(
                new SubagentActivityQuery(parent),
                cancellationToken: cancellationToken).ConfigureAwait(false), true);
        }
    }
}
