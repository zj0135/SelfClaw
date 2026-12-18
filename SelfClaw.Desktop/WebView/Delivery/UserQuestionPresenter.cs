using SelfClaw.Application.Questions;
using SelfClaw.Core.Runtime;
using SelfClaw.Presentation.Questions;

namespace SelfClaw.Desktop.WebView.Delivery;

internal sealed class UserQuestionPresenter : IDisposable
{
    private readonly UserQuestionViewModel _viewModel;
    private readonly WebViewHostChannel _channel;
    private Guid? _publishedId;
    private bool _disposed;

    public UserQuestionPresenter(
        UserQuestionViewModel viewModel,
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

    public bool Resolve(Guid requestId, bool skipped, IReadOnlyList<UserQuestionPromptSubmission>? answers)
        => _viewModel.Resolve(requestId, skipped, answers);

    public bool Resolve(Guid requestId, UserQuestionAnswer answer)
        => _viewModel.Resolve(requestId, answer);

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

    private void OnStateChanged(UserQuestionState state)
    {
        if (!_disposed)
        {
            Publish(state, force: false);
        }
    }

    private void Publish(UserQuestionState state, bool force)
    {
        var current = state.Question?.RequestId;
        if (!force && current == _publishedId)
        {
            return;
        }

        if (_channel.PostPush(ToWirePayload(state, requestId: null)))
        {
            _publishedId = current;
        }
    }

    private static object ToWirePayload(UserQuestionState state, string? requestId)
        => new
        {
            type = "user-question/state",
            requestId,
            revision = state.Revision,
            conversationTitle = state.ConversationTitle,
            question = state.Question
        };
}
