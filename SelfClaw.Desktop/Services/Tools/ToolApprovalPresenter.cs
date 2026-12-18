using SelfClaw.Core.Runtime;
using SelfClaw.Desktop.Services.WebView;
using SelfClaw.Presentation.Approvals;

namespace SelfClaw.Desktop.Services.Tools;

internal sealed class ToolApprovalPresenter : IDisposable
{
    private readonly ToolApprovalViewModel _viewModel;
    private readonly WebViewHostChannel _channel;
    private Guid? _publishedId;
    private bool _disposed;

    public ToolApprovalPresenter(
        ToolApprovalViewModel viewModel,
        WebViewHostChannel channel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        ArgumentNullException.ThrowIfNull(channel);

        _viewModel = viewModel;
        _channel = channel;
        _viewModel.StateChanged += OnStateChanged;
        _channel.ReadyChanged += OnReadyChanged;
    }

    public object Capture(string? requestId = null)
        => ToWirePayload(_viewModel.CaptureState(), requestId);

    public bool Resolve(Guid id, ToolApprovalDecision decision)
        => _viewModel.Resolve(id, decision);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _viewModel.StateChanged -= OnStateChanged;
        _channel.ReadyChanged -= OnReadyChanged;
    }

    private void OnReadyChanged(bool ready)
    {
        if (ready && !_disposed)
        {
            Publish(_viewModel.CaptureState(), force: true);
        }
    }

    private void OnStateChanged(ToolApprovalState state)
    {
        if (!_disposed)
        {
            Publish(state, force: false);
        }
    }

    private void Publish(ToolApprovalState state, bool force)
    {
        var current = state.Approval?.ToolExecutionId;
        if (!force && current == _publishedId)
        {
            return;
        }

        if (_channel.PostPush(ToWirePayload(state, requestId: null)))
        {
            _publishedId = current;
        }
    }

    private static object ToWirePayload(ToolApprovalState state, string? requestId)
        => new
        {
            type = "tool-approval/state",
            requestId,
            revision = state.Revision,
            approval = state.Approval,
            conversationTitle = state.ConversationTitle
        };
}
