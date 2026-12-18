using System.Text;
using SelfClaw.Application.AgentActivity;
using SelfClaw.Application.Approvals;
using SelfClaw.Core.Interfaces;
using SelfClaw.Core.Runtime;
using SelfClaw.Desktop.Services.WebView;
using SelfClaw.Presentation.Approvals;

namespace SelfClaw.Desktop.Services.Tools;

internal sealed class ToolApprovalPresenter : IDisposable
{
    private readonly ToolApprovalCoordinator _handler;
    private readonly AgentActivityCoordinator _activity;
    private readonly IHostNotificationService _notifications;
    private readonly WebViewHostChannel _channel;
    private readonly IUiDispatcher _dispatcher;
    private Guid? _publishedId;
    private bool _disposed;
    private int _queued;
    private long _revision;

    public ToolApprovalPresenter(ToolApprovalCoordinator handler, AgentActivityCoordinator activity,
        IHostNotificationService notifications, WebViewHostChannel channel, IUiDispatcher dispatcher)
    {
        _handler = handler;
        _activity = activity;
        _notifications = notifications;
        _channel = channel;
        _dispatcher = dispatcher;
        _handler.ApprovalRequested += OnRequested;
        _activity.SnapshotChanged += OnActivityChanged;
        _channel.ReadyChanged += OnReadyChanged;
    }

    public object Capture(string? requestId = null)
    {
        var snapshot = _activity.CurrentSnapshot;
        var approval = snapshot.Approval is { } request
            ? new PendingToolApproval(
                request.ToolExecutionId,
                request.ConversationId,
                request.ToolName,
                request.DisplayName,
                request.Description,
                request.ArgumentsJson,
                snapshot.ConversationTitle,
                request.SourceKind,
                request.SourceId,
                request.TransportSummary,
                request.AnnotationsJson)
            : null;
        return new
        {
            type = "tool-approval/state",
            requestId,
            revision = Interlocked.Increment(ref _revision),
            approval,
            conversationTitle = snapshot.ConversationTitle
        };
    }

    public bool Resolve(Guid id, ToolApprovalDecision decision) => _handler.TryResolve(id, decision);

    public void Dispose()
    {
        _disposed = true;
        _handler.ApprovalRequested -= OnRequested;
        _activity.SnapshotChanged -= OnActivityChanged;
        _channel.ReadyChanged -= OnReadyChanged;
    }

    private void OnRequested(ToolApprovalRequest request)
    {
        var arguments = request.ArgumentsJson;
        if (arguments.Length > 2000) arguments = arguments[..2000] + "…";
        _notifications.ShowToolApproval(request.ToolExecutionId, request.ConversationId, request.DisplayName,
            BuildApprovalBody(request, arguments));
    }

    private static string BuildApprovalBody(ToolApprovalRequest request, string arguments)
    {
        var body = new StringBuilder(request.Description);
        body.AppendLine();
        body.Append(arguments);
        return body.ToString();
    }

    private void OnReadyChanged(bool ready) { if (ready) Publish(force: true); }
    private void OnActivityChanged(object? sender, AgentActivitySnapshot snapshot)
    {
        if (_disposed || _dispatcher.IsShuttingDown || Interlocked.Exchange(ref _queued, 1) != 0) return;
        _dispatcher.Post(() => { Interlocked.Exchange(ref _queued, 0); Publish(force: false); });
    }

    private void Publish(bool force)
    {
        if (_disposed) return;
        var current = _activity.CurrentSnapshot.Approval?.ToolExecutionId;
        if (!force && current == _publishedId) return;
        if (_channel.PostPush(Capture())) _publishedId = current;
    }
}
