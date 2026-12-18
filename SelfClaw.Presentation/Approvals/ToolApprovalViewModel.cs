using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using SelfClaw.Application.AgentActivity;
using SelfClaw.Application.Approvals;
using SelfClaw.Core.Interfaces;
using SelfClaw.Core.Runtime;

namespace SelfClaw.Presentation.Approvals;

public sealed partial class ToolApprovalViewModel : ObservableObject, IDisposable
{
    private const int MaximumNotificationArgumentLength = 2000;

    private readonly ToolApprovalCoordinator _handler;
    private readonly AgentActivityCoordinator _activity;
    private readonly IHostNotificationService? _notifications;
    private readonly IUiDispatcher _dispatcher;
    private PendingToolApproval? _currentApproval;
    private string? _conversationTitle;
    private long _revision;
    private int _queued;
    private bool _disposed;

    public ToolApprovalViewModel(
        ToolApprovalCoordinator handler,
        AgentActivityCoordinator activity,
        IUiDispatcher dispatcher,
        IHostNotificationService? notifications = null)
    {
        ArgumentNullException.ThrowIfNull(handler);
        ArgumentNullException.ThrowIfNull(activity);
        ArgumentNullException.ThrowIfNull(dispatcher);

        _handler = handler;
        _activity = activity;
        _dispatcher = dispatcher;
        _notifications = notifications;

        _handler.ApprovalRequested += OnRequested;
        _activity.SnapshotChanged += OnActivityChanged;
        SyncFromSnapshot(_activity.CurrentSnapshot, notifyStateChanged: false);
    }

    public event Action<ToolApprovalState>? StateChanged;

    public PendingToolApproval? CurrentApproval => _currentApproval;

    public string? ConversationTitle => _conversationTitle;

    public bool HasPendingApproval => _currentApproval is not null;

    public long Revision => Volatile.Read(ref _revision);

    public ToolApprovalState CaptureState()
    {
        var snapshot = _activity.CurrentSnapshot;
        var approval = Project(snapshot);
        var revision = Interlocked.Increment(ref _revision);
        _currentApproval = approval;
        _conversationTitle = snapshot.ConversationTitle;
        return new ToolApprovalState(approval, snapshot.ConversationTitle, revision);
    }

    public bool Resolve(Guid toolExecutionId, ToolApprovalDecision decision)
        => _handler.TryResolve(toolExecutionId, decision);

    public bool ApproveCurrent()
        => _currentApproval is { } approval && Resolve(approval.ToolExecutionId, ToolApprovalDecision.Approved);

    public bool DenyCurrent()
        => _currentApproval is { } approval && Resolve(approval.ToolExecutionId, ToolApprovalDecision.Denied);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _handler.ApprovalRequested -= OnRequested;
        _activity.SnapshotChanged -= OnActivityChanged;
    }

    private void OnRequested(ToolApprovalRequest request)
    {
        if (_notifications is null)
        {
            return;
        }

        var arguments = request.ArgumentsJson;
        if (arguments.Length > MaximumNotificationArgumentLength)
        {
            arguments = arguments[..MaximumNotificationArgumentLength] + "…";
        }

        _notifications.ShowToolApproval(
            request.ToolExecutionId,
            request.ConversationId,
            request.DisplayName,
            BuildApprovalBody(request, arguments));
    }

    private void OnActivityChanged(object? sender, AgentActivitySnapshot snapshot)
    {
        if (_disposed || _dispatcher.IsShuttingDown || Interlocked.Exchange(ref _queued, 1) != 0)
        {
            return;
        }

        _dispatcher.Post(() =>
        {
            Interlocked.Exchange(ref _queued, 0);
            if (!_disposed)
            {
                SyncFromSnapshot(_activity.CurrentSnapshot, notifyStateChanged: true);
            }
        });
    }

    private void SyncFromSnapshot(AgentActivitySnapshot snapshot, bool notifyStateChanged)
    {
        var nextApproval = Project(snapshot);
        var approvalChanged = nextApproval?.ToolExecutionId != _currentApproval?.ToolExecutionId;
        var titleChanged = !string.Equals(snapshot.ConversationTitle, _conversationTitle, StringComparison.Ordinal);

        _currentApproval = nextApproval;
        _conversationTitle = snapshot.ConversationTitle;

        if (!approvalChanged && !titleChanged)
        {
            return;
        }

        OnPropertyChanged(nameof(CurrentApproval));
        OnPropertyChanged(nameof(HasPendingApproval));
        OnPropertyChanged(nameof(ConversationTitle));

        if (!notifyStateChanged || !approvalChanged)
        {
            return;
        }

        var revision = Interlocked.Increment(ref _revision);
        OnPropertyChanged(nameof(Revision));
        StateChanged?.Invoke(new ToolApprovalState(nextApproval, snapshot.ConversationTitle, revision));
    }

    private static PendingToolApproval? Project(AgentActivitySnapshot snapshot)
        => snapshot.Approval is { } request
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

    private static string BuildApprovalBody(ToolApprovalRequest request, string arguments)
    {
        var body = new StringBuilder(request.Description);
        body.AppendLine();
        body.Append(arguments);
        return body.ToString();
    }
}
