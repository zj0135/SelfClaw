using SelfClaw.Desktop.Services.WebView;
using SelfClaw.Presentation.ConversationInputs;

namespace SelfClaw.Desktop.Services.ConversationInputs;

/// <summary>
/// Thin WebView delivery adapter forwarding <see cref="ConversationQueueViewModel"/> snapshots onto
/// <see cref="WebViewHostChannel"/>.
/// </summary>
internal sealed class ConversationInputPublisher : IDisposable
{
    private readonly ConversationQueueViewModel _viewModel;
    private readonly WebViewHostChannel _channel;
    private bool _disposed;

    public ConversationInputPublisher(
        ConversationQueueViewModel viewModel,
        WebViewHostChannel channel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        ArgumentNullException.ThrowIfNull(channel);

        _viewModel = viewModel;
        _channel = channel;
        _viewModel.StatePublished += OnStatePublished;
        _channel.ReadyChanged += OnReadyChanged;
    }

    internal Task SubscribeAsync(Guid subscriptionId, Guid conversationId, string? requestId, CancellationToken cancellationToken)
        => _viewModel.SubscribeAsync(subscriptionId, conversationId, requestId, cancellationToken);

    internal Task GetStateAsync(Guid subscriptionId, string? requestId, CancellationToken cancellationToken)
        => _viewModel.GetStateAsync(subscriptionId, requestId, cancellationToken);

    internal void Unsubscribe(Guid subscriptionId)
        => _viewModel.Unsubscribe(subscriptionId);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _viewModel.StatePublished -= OnStatePublished;
        _channel.ReadyChanged -= OnReadyChanged;
    }

    private void OnStatePublished(Guid subscriptionId, ConversationQueueState state, string? requestId)
    {
        if (_disposed)
        {
            return;
        }

        if (requestId is null && !_channel.IsReady)
        {
            return;
        }

        var payload = ConversationQueueStateFormatter.Create(subscriptionId, state, requestId);
        _channel.PostResponse(payload);
    }

    private void OnReadyChanged(bool ready)
    {
        if (!ready || _disposed)
        {
            return;
        }

        _viewModel.RequestActiveRefresh();
    }
}
