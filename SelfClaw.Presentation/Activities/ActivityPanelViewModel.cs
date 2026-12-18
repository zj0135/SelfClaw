using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using SelfClaw.Application.Subagents;
using SelfClaw.Core.Interfaces;
using SelfClaw.Core.Models;

namespace SelfClaw.Presentation.Activities;

public sealed partial class ActivityPanelViewModel : ObservableObject, IDisposable
{
    private static readonly ActivityPanelState EmptyState = new(null, []);

    private readonly SubagentActivityService _activity;
    private readonly ActivityPanelSnapshotBuilder _builder;
    private readonly IActivityPanelScopeSource _source;
    private readonly IUiDispatcher _dispatcher;
    private readonly ILogger<ActivityPanelViewModel> _logger;
    private readonly ISubagentTaskCoordinator? _tasks;

    private ActivityPanelSubscription? _query;
    private ActivityPanelState _currentState = EmptyState;
    private Guid? _observedParent;
    private long _generation;
    private long _revision;
    private long _lastCaptureSequence;
    private bool _pumping;
    private bool _dirty;
    private bool _disposed;

    public ActivityPanelViewModel(
        SubagentActivityService activity,
        ActivityPanelSnapshotBuilder builder,
        IActivityPanelScopeSource source,
        IUiDispatcher dispatcher,
        ILogger<ActivityPanelViewModel> logger,
        ISubagentTaskCoordinator? tasks = null)
    {
        ArgumentNullException.ThrowIfNull(activity);
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(logger);

        _activity = activity;
        _builder = builder;
        _source = source;
        _dispatcher = dispatcher;
        _logger = logger;
        _tasks = tasks;

        _observedParent = source.CaptureActivityParent();
        _activity.Changed += OnActivityChanged;
        _source.PropertyChanged += OnSourceChanged;
    }

    public event Action<ActivityPanelPublication>? PublicationAvailable;

    public event Action<Guid, string>? PublicationQueued;

    public event Action<string?, string>? SubscriptionError;

    public event Action? ScopeReset;

    public ActivityPanelState CurrentState => _currentState;

    public Guid? ParentConversationId => _currentState.ParentConversationId;

    public IReadOnlyList<ActivityPanelSection> Sections => _currentState.Sections;

    public string? StateError => _currentState.StateError;

    public Guid? ActiveSubscriptionId => _query?.SubscriptionId;

    public Task SubscribeAsync(
        Guid subscriptionId,
        Guid? expectedParent,
        string? requestId = null,
        CancellationToken cancellationToken = default)
    {
        _dispatcher.VerifyAccess();
        ObjectDisposedException.ThrowIf(_disposed, this);
        var parent = _source.CaptureActivityParent();
        if (parent != expectedParent)
        {
            throw new InvalidOperationException("activity-scope-mismatch");
        }

        Reset();
        _observedParent = parent;
        _query = new ActivityPanelSubscription(subscriptionId, parent, ++_generation);
        return RespondAsync(_query, requestId, cancellationToken);
    }

    public Task GetStateAsync(
        Guid subscriptionId,
        string? cursor = null,
        string? requestId = null,
        CancellationToken cancellationToken = default)
    {
        var query = RequireSubscription(subscriptionId);
        _query = query with { Cursor = cursor, Generation = ++_generation };
        return RespondAsync(_query, requestId, cancellationToken);
    }

    public Task SelectDetailAsync(
        Guid subscriptionId,
        Guid selectionId,
        Guid? taskId,
        int? blockOffset = null,
        string? contentVersion = null,
        string? requestId = null,
        CancellationToken cancellationToken = default)
    {
        var query = RequireSubscription(subscriptionId);
        if (blockOffset is not null && contentVersion is null)
        {
            throw new ArgumentException("content-version-required");
        }

        _query = query with
        {
            Generation = ++_generation,
            DetailSelectionId = selectionId,
            TaskId = taskId,
            BlockOffset = blockOffset,
            ContentVersion = contentVersion
        };
        return RespondAsync(_query, requestId, cancellationToken);
    }

    public ActivityPanelSubscription RequireSubscription(Guid subscriptionId)
    {
        _dispatcher.VerifyAccess();
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_query is not { } query ||
            query.SubscriptionId != subscriptionId ||
            _source.CaptureActivityParent() != query.ParentConversationId)
        {
            throw new InvalidOperationException("activity-subscription-invalid");
        }

        if (query.ParentConversationId is Guid parent && _activity.IsScopeClosed(parent))
        {
            throw new InvalidOperationException("activity-scope-closed");
        }

        return query;
    }

    public void Unsubscribe(Guid subscriptionId)
    {
        _dispatcher.VerifyAccess();
        if (_query?.SubscriptionId == subscriptionId)
        {
            Reset();
        }
    }

    public void Reset()
    {
        _generation++;
        _query = null;
        _dirty = false;
        _currentState = EmptyState;
        NotifyStatePropertiesChanged();
        ScopeReset?.Invoke();
    }

    public async Task<SubagentTaskView> CancelTaskAsync(
        Guid subscriptionId,
        Guid taskId,
        CancellationToken cancellationToken = default)
    {
        var tasks = _tasks ?? throw new InvalidOperationException("Subagent task coordinator is not configured.");
        var query = RequireSubscription(subscriptionId);
        var parent = query.ParentConversationId ?? throw new InvalidOperationException("activity-scope-missing");
        var owned = await Task.Run(() => _activity.GetDetailAsync(parent, taskId, cancellationToken: cancellationToken), cancellationToken);
        // Check ownership and the selected scope immediately before accepting the command. After acceptance,
        // navigating away only ends the display subscription, never the cancellation operation.
        var operation = await _dispatcher.InvokeAsync(() =>
        {
            RequireSubscription(subscriptionId);
            if (owned is null)
            {
                throw new InvalidOperationException("task-not-found");
            }

            return tasks.CancelAsync(new SubagentTaskCommand(parent, taskId), cancellationToken);
        });
        return await operation;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _activity.Changed -= OnActivityChanged;
        _source.PropertyChanged -= OnSourceChanged;
        if (_dispatcher.CheckAccess())
        {
            Reset();
        }
        else
        {
            _query = null;
            _dirty = false;
            _pumping = false;
        }
    }

    private async Task RespondAsync(ActivityPanelSubscription query, string? requestId, CancellationToken cancellationToken)
    {
        var state = await BuildAsync(query, cancellationToken);
        await _dispatcher.InvokeAsync(() =>
        {
            if (!IsCurrent(query))
            {
                SubscriptionError?.Invoke(requestId, "activity-subscription-changed");
                return;
            }

            Publish(query.SubscriptionId, state, requestId);
        });
    }

    private Task<ActivityPanelState> BuildAsync(ActivityPanelSubscription query, CancellationToken cancellationToken)
        => Task.Run(() => _builder.BuildAsync(ToQuery(query), cancellationToken), cancellationToken);

    private static ActivityPanelQuery ToQuery(ActivityPanelSubscription subscription)
        => new(
            subscription.ParentConversationId,
            subscription.Cursor,
            subscription.DetailSelectionId,
            subscription.TaskId,
            subscription.BlockOffset,
            subscription.ContentVersion);

    private void OnActivityChanged(Guid parent)
    {
        if (_dispatcher.IsShuttingDown)
        {
            return;
        }

        _dispatcher.Post(() =>
        {
            if (_disposed || _query?.ParentConversationId != parent)
            {
                return;
            }

            if (_activity.IsScopeClosed(parent))
            {
                var subscriptionId = _query.SubscriptionId;
                _query = _query with { Generation = ++_generation };
                ScopeReset?.Invoke();
                Publish(subscriptionId, new ActivityPanelState(parent, [], StateError: "activity-scope-closed"), requestId: null);
                return;
            }

            _dirty = true;
            if (!_pumping)
            {
                Observe(PumpAsync());
            }
        });
    }

    private async Task PumpAsync()
    {
        _pumping = true;
        try
        {
            while (_dirty && _query is { } query && !_disposed)
            {
                _dirty = false;
                var state = await BuildAsync(query, CancellationToken.None);
                // The service already coalesces text at 120ms; a second debounce would starve continuous output.
                if (IsCurrent(query))
                {
                    Publish(query.SubscriptionId, state, requestId: null);
                }
            }
        }
        finally
        {
            _pumping = false;
        }
    }

    private void Publish(Guid subscriptionId, ActivityPanelState state, string? requestId)
    {
        _dispatcher.VerifyAccess();
        if (state.CaptureSequence > 0 && state.CaptureSequence < _lastCaptureSequence)
        {
            if (requestId is not null)
            {
                PublicationQueued?.Invoke(subscriptionId, requestId);
            }

            return;
        }

        _lastCaptureSequence = Math.Max(_lastCaptureSequence, state.CaptureSequence);
        var revision = checked(++_revision);
        if (state.Sections.FirstOrDefault()?.ListReset == true && _query is not null)
        {
            _query = _query with { Cursor = null };
        }

        _currentState = state;
        NotifyStatePropertiesChanged();
        PublicationAvailable?.Invoke(new ActivityPanelPublication(subscriptionId, revision, state, requestId));
    }

    private bool IsCurrent(ActivityPanelSubscription query)
        => !_disposed &&
           _query?.Generation == query.Generation &&
           _source.CaptureActivityParent() == query.ParentConversationId &&
           (query.ParentConversationId is not Guid parent || !_activity.IsScopeClosed(parent));

    private void OnSourceChanged(object? sender, PropertyChangedEventArgs e)
    {
        _dispatcher.VerifyAccess();
        var parent = _source.CaptureActivityParent();
        if (parent == _observedParent)
        {
            return;
        }

        _observedParent = parent;
        Reset();
    }

    private void NotifyStatePropertiesChanged()
    {
        OnPropertyChanged(nameof(CurrentState));
        OnPropertyChanged(nameof(ParentConversationId));
        OnPropertyChanged(nameof(Sections));
        OnPropertyChanged(nameof(StateError));
        OnPropertyChanged(nameof(ActiveSubscriptionId));
    }

    private void Observe(Task operation)
        => _ = operation.ContinueWith(
            failed => _logger.LogWarning(failed.Exception, "Activity publication failed."),
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted,
            TaskScheduler.Default);
}
