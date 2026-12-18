using Microsoft.Extensions.Logging;
using SelfClaw.Core.Interfaces;
using SelfClaw.Core.Models;
using SelfClaw.Presentation.Activities;

namespace SelfClaw.Desktop.WebView.Delivery;

internal sealed class ActivityPanelPublisher : IDisposable
{
    private readonly ActivityPanelViewModel _viewModel;
    private readonly WebViewHostChannel _channel;
    private readonly IUiDispatcher _dispatcher;
    private readonly ActivityPanelDelivery _delivery;
    private bool _disposed;

    public ActivityPanelPublisher(
        ActivityPanelViewModel viewModel,
        WebViewHostChannel channel,
        IUiDispatcher dispatcher,
        ILogger<ActivityPanelPublisher> logger,
        TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        ArgumentNullException.ThrowIfNull(channel);
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(logger);

        _viewModel = viewModel;
        _channel = channel;
        _dispatcher = dispatcher;
        _delivery = new ActivityPanelDelivery(channel, dispatcher, time ?? TimeProvider.System, logger);

        _viewModel.PublicationAvailable += OnPublicationAvailable;
        _viewModel.PublicationQueued += OnPublicationQueued;
        _viewModel.SubscriptionError += OnSubscriptionError;
        _viewModel.ScopeReset += OnScopeReset;
        _channel.ReadyChanged += OnReadyChanged;
    }

    internal Task SubscribeAsync(Guid subscriptionId, Guid? expectedParent, string? requestId, CancellationToken cancellationToken)
        => _viewModel.SubscribeAsync(subscriptionId, expectedParent, requestId, cancellationToken);

    internal Task GetStateAsync(Guid subscriptionId, string? cursor, string? requestId, CancellationToken cancellationToken)
    {
        _viewModel.RequireSubscription(subscriptionId);
        _delivery.Resume();
        return _viewModel.GetStateAsync(subscriptionId, cursor, requestId, cancellationToken);
    }

    internal Task SelectDetailAsync(
        Guid subscriptionId,
        Guid selectionId,
        Guid? taskId,
        int? blockOffset,
        string? contentVersion,
        string? requestId,
        CancellationToken cancellationToken)
        => _viewModel.SelectDetailAsync(subscriptionId, selectionId, taskId, blockOffset, contentVersion, requestId, cancellationToken);

    internal ActivityPanelSubscription RequireSubscription(Guid subscriptionId)
        => _viewModel.RequireSubscription(subscriptionId);

    internal void Unsubscribe(Guid subscriptionId)
        => _viewModel.Unsubscribe(subscriptionId);

    internal bool Acknowledge(Guid subscriptionId, long revision)
        => _delivery.Acknowledge(subscriptionId, revision);

    internal Task<SubagentTaskView> CancelTaskAsync(Guid subscriptionId, Guid taskId, CancellationToken cancellationToken)
        => _viewModel.CancelTaskAsync(subscriptionId, taskId, cancellationToken);

    public void Dispose()
    {
        _dispatcher.VerifyAccess();
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _viewModel.PublicationAvailable -= OnPublicationAvailable;
        _viewModel.PublicationQueued -= OnPublicationQueued;
        _viewModel.SubscriptionError -= OnSubscriptionError;
        _viewModel.ScopeReset -= OnScopeReset;
        _channel.ReadyChanged -= OnReadyChanged;
        _delivery.Dispose();
    }

    private void OnPublicationAvailable(ActivityPanelPublication publication)
    {
        if (_disposed)
        {
            return;
        }

        var wireState = new ActivityPanelWireState(
            publication.SubscriptionId,
            publication.State.ParentConversationId,
            publication.Revision,
            publication.State.Sections,
            publication.RequestId,
            publication.State.StateError,
            CaptureSequence: publication.State.CaptureSequence);
        if (WebViewHostChannel.SerializeToUtf8Bytes(wireState).Length > ActivityPanelProjection.MaximumPayloadBytes)
        {
            throw new InvalidOperationException("activity-payload-too-large");
        }

        _delivery.Offer(wireState);
    }

    private void OnPublicationQueued(Guid subscriptionId, string requestId)
    {
        if (!_disposed)
        {
            _channel.PostResponse(new { type = "activity-panel/queued", requestId, subscriptionId });
        }
    }

    private void OnSubscriptionError(string? requestId, string error)
    {
        if (!_disposed)
        {
            _channel.PostResponse(new { type = "activity-panel/error", requestId, error });
        }
    }

    private void OnScopeReset()
    {
        if (!_disposed)
        {
            _delivery.Reset();
        }
    }

    private void OnReadyChanged(bool ready)
    {
        if (_disposed)
        {
            return;
        }

        if (ready)
        {
            _delivery.Ready();
        }
        else
        {
            _viewModel.Reset();
        }
    }
}
