using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using SelfClaw.Application.ConversationInputs;
using SelfClaw.Application.Runtime;
using SelfClaw.Core.Interfaces;
using SelfClaw.Core.Models;

namespace SelfClaw.Presentation.ConversationInputs;

/// <summary>
/// Presentation ViewModel for the active conversation's durable input queue. Notifications are
/// invalidations only; every refresh re-reads the durable store, so an old revision can never roll a
/// newer selection back. Run changes re-evaluate the host-owned steer verdict.
/// </summary>
public sealed partial class ConversationQueueViewModel : ObservableObject, IDisposable
{
    private readonly IConversationInputStore _store;
    private readonly ConversationInputChangeNotifier _changes;
    private readonly ConversationRunCoordinator _runs;
    private readonly IUiDispatcher _dispatcher;
    private readonly ILogger<ConversationQueueViewModel> _logger;
    private readonly ConversationInputService? _inputs;

    private Guid? _subscriptionId;
    private Guid? _conversationId;
    private ConversationInputQueueState? _currentDomainState;
    private ConversationQueueState? _currentState;
    private bool _disposed;

    public ConversationQueueViewModel(
        IConversationInputStore store,
        ConversationInputChangeNotifier changes,
        ConversationRunCoordinator runs,
        IUiDispatcher dispatcher,
        ILogger<ConversationQueueViewModel> logger,
        ConversationInputService? inputs = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(changes);
        ArgumentNullException.ThrowIfNull(runs);
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(logger);

        _store = store;
        _changes = changes;
        _runs = runs;
        _dispatcher = dispatcher;
        _logger = logger;
        _inputs = inputs;

        _changes.Changed += OnChanged;
        _runs.Changed += OnRunChanged;
    }

    public event Action<Guid, ConversationQueueState, string?>? StatePublished;

    public Guid? ActiveSubscriptionId => _subscriptionId;

    public Guid? ActiveConversationId => _conversationId;

    public ConversationQueueState? CurrentState => _currentState;

    public bool IsPaused => _currentState?.Paused ?? false;

    public bool CanSteer => _currentState?.CanSteer ?? false;

    public IReadOnlyList<ConversationQueueItem> Items => _currentState?.Items ?? [];

    internal ConversationInputQueueState? CurrentDomainState => _currentDomainState;

    public Task SubscribeAsync(
        Guid subscriptionId,
        Guid conversationId,
        string? requestId = null,
        CancellationToken cancellationToken = default)
    {
        _dispatcher.VerifyAccess();
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (subscriptionId == Guid.Empty || conversationId == Guid.Empty)
        {
            throw new ArgumentException("A queue subscription requires both identities.");
        }

        _currentDomainState = null;
        _currentState = null;
        _subscriptionId = subscriptionId;
        _conversationId = conversationId;
        OnPropertyChanged(nameof(ActiveSubscriptionId));
        OnPropertyChanged(nameof(ActiveConversationId));
        NotifyStatePropertiesChanged();
        return RefreshAsync(requestId, cancellationToken);
    }

    public Task GetStateAsync(
        Guid subscriptionId,
        string? requestId = null,
        CancellationToken cancellationToken = default)
    {
        _dispatcher.VerifyAccess();
        RequireSubscription(subscriptionId);
        return RefreshAsync(requestId, cancellationToken);
    }

    public void Unsubscribe(Guid subscriptionId)
    {
        _dispatcher.VerifyAccess();
        if (_subscriptionId == subscriptionId)
        {
            _subscriptionId = null;
            _conversationId = null;
            _currentDomainState = null;
            _currentState = null;
            OnPropertyChanged(nameof(ActiveSubscriptionId));
            OnPropertyChanged(nameof(ActiveConversationId));
            NotifyStatePropertiesChanged();
        }
    }

    public void RequestActiveRefresh()
    {
        if (_disposed || _conversationId is null || _dispatcher.IsShuttingDown)
        {
            return;
        }

        ScheduleRefresh(expectedConversation: null);
    }

    public Task<ConversationInputUpdateResult> EditAsync(
        Guid inputId,
        int expectedRevision,
        string prompt,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(prompt);
        return RequireInputService().EditAsync(inputId, expectedRevision, prompt, cancellationToken);
    }

    public Task<ConversationInputUpdateResult> CancelAsync(
        Guid inputId,
        int expectedRevision,
        CancellationToken cancellationToken = default)
        => RequireInputService().CancelAsync(inputId, expectedRevision, cancellationToken);

    public Task<ConversationInputQueueState> PauseAsync(
        Guid conversationId,
        long expectedQueueRevision,
        string reason = ConversationInputReason.QueuePaused,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(reason);
        return RequireInputService().PauseAsync(conversationId, expectedQueueRevision, reason, cancellationToken);
    }

    public Task<ConversationInputQueueState> ResumeAsync(
        Guid conversationId,
        long expectedQueueRevision,
        CancellationToken cancellationToken = default)
        => RequireInputService().ResumeAsync(conversationId, expectedQueueRevision, cancellationToken);

    public Task<ConversationInputUpdateResult> RetryAsync(
        Guid inputId,
        int expectedRevision,
        CancellationToken cancellationToken = default)
        => RequireInputService().RetryAsync(inputId, expectedRevision, cancellationToken);

    public Task<ConversationInputUpdateResult> PromoteAsync(
        Guid inputId,
        int expectedRevision,
        Guid targetTurnId,
        CancellationToken cancellationToken = default)
        => RequireInputService().PromoteAsync(inputId, expectedRevision, targetTurnId, cancellationToken);

    public Task<ConversationInputDetail?> GetDetailAsync(
        Guid inputId,
        CancellationToken cancellationToken = default)
        => RequireInputService().GetDetailAsync(inputId, cancellationToken);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _changes.Changed -= OnChanged;
        _runs.Changed -= OnRunChanged;
        _subscriptionId = null;
        _conversationId = null;
        _currentDomainState = null;
        _currentState = null;
    }

    public static ConversationQueueState ProjectState(ConversationInputQueueState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var items = state.Items.Select(item => new ConversationQueueItem(
            item.InputId,
            item.Sequence,
            item.Kind.ToString().ToLowerInvariant(),
            item.Status.ToString().ToLowerInvariant(),
            item.Revision,
            Limit(item.Preview, 200) ?? string.Empty,
            Limit(item.ReasonCode, 128),
            Limit(item.ErrorMessage, 1024),
            item.AttachmentCount)).ToArray();

        return new ConversationQueueState(
            state.ConversationId,
            state.QueueRevision,
            state.Paused,
            Limit(state.PauseReason, 1024),
            state.CanSteer,
            Limit(state.SteerReason, 128),
            state.SteerTargetTurnId,
            items);
    }

    private ConversationInputService RequireInputService()
        => _inputs ?? throw new InvalidOperationException("Conversation input service is not configured.");

    private void RequireSubscription(Guid subscriptionId)
    {
        if (_subscriptionId != subscriptionId)
        {
            throw new InvalidOperationException("conversation-input-subscription-invalid");
        }
    }

    private void OnChanged(Guid conversationId)
    {
        if (_disposed || _conversationId != conversationId || _dispatcher.IsShuttingDown)
        {
            return;
        }

        ScheduleRefresh(conversationId);
    }

    private void OnRunChanged(ConversationRunChange change)
    {
        if (_disposed || _conversationId != change.Handle.ConversationId || _dispatcher.IsShuttingDown)
        {
            return;
        }

        ScheduleRefresh(change.Handle.ConversationId);
    }

    // Marshals onto the dispatcher and observes the async refresh so a failure can never surface as an
    // unobserved exception or an async-void continuation.
    private void ScheduleRefresh(Guid? expectedConversation)
    {
        _ = _dispatcher.InvokeAsync(() => RefreshSafelyAsync(expectedConversation)).Unwrap();
    }

    private async Task RefreshSafelyAsync(Guid? expectedConversation)
    {
        try
        {
            if (expectedConversation is { } id && _conversationId != id)
            {
                return;
            }

            await RefreshAsync(null, CancellationToken.None);
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Failed to refresh the queue state for {ConversationId}.", expectedConversation);
        }
    }

    private async Task RefreshAsync(string? requestId, CancellationToken cancellationToken)
    {
        if (_conversationId is not { } conversationId || _subscriptionId is not { } subscriptionId)
        {
            return;
        }

        var state = await Task.Run(() => _store.GetQueueStateAsync(conversationId, cancellationToken), cancellationToken);
        await _dispatcher.InvokeAsync(() =>
        {
            if (_disposed || _conversationId != conversationId || _subscriptionId != subscriptionId)
            {
                return;
            }

            if (_currentDomainState is { } newer && newer.QueueRevision > state.QueueRevision)
            {
                state = newer;
            }

            var run = _runs.GetActiveRun(conversationId);
            var (canSteer, steerReason, steerTargetTurnId) = ConversationInputSteerPolicy.Evaluate(run);
            state = state with { CanSteer = canSteer, SteerReason = steerReason, SteerTargetTurnId = steerTargetTurnId };
            // The input a run was started for is that run's own trigger, not queue backlog: listing it
            // would make an immediately-dispatched send mount a queue card that unmounts the moment it
            // is consumed. Claimed inputs stay in the snapshot so it remains a faithful read of the
            // durable waiting set; the card hides them because the transcript owns the running input.
            if (run?.StartingInputId is { } starting && state.Items.Count > 0)
            {
                state = state with { Items = state.Items.Where(item => item.InputId != starting).ToArray() };
            }

            _currentDomainState = state;
            var presentationState = ProjectState(state);
            _currentState = presentationState;
            NotifyStatePropertiesChanged();
            StatePublished?.Invoke(subscriptionId, presentationState, requestId);
        });
    }

    private void NotifyStatePropertiesChanged()
    {
        OnPropertyChanged(nameof(CurrentState));
        OnPropertyChanged(nameof(IsPaused));
        OnPropertyChanged(nameof(CanSteer));
        OnPropertyChanged(nameof(Items));
    }

    private static string? Limit(string? value, int length)
        => value?.Length > length ? value[..length] : value;
}
