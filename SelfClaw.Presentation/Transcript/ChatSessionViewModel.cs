using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SelfClaw.Application.ConversationInputs;
using SelfClaw.Application.Runtime;
using SelfClaw.Core.Interfaces;
using SelfClaw.Core.Models;
using SelfClaw.Presentation.Shell;
using SelfClaw.Presentation.Workspace;

namespace SelfClaw.Presentation.Transcript;

public sealed partial class ChatSessionViewModel : ObservableObject, IDisposable
{
    private static readonly TimeSpan StreamingPublishInterval = TimeSpan.FromMilliseconds(120);
    private static readonly TranscriptRenderState EmptyState = new([], false, [], null, false);

    private readonly TranscriptChangeSignal? _transcriptSignal;
    private readonly ShellSelectionState? _selectionState;
    private readonly ConversationSessionCoordinator? _conversationSessions;
    private readonly ConversationRunCoordinator? _runs;
    private readonly IConversationInputCoordinator? _conversationInputs;
    private readonly TranscriptProjection _projection;
    private readonly WorkspaceSelectorViewModel? _workspaces;
    private readonly ComposerViewModel? _composer;
    private readonly ConversationNavigationViewModel? _navigation;
    private readonly IUiDispatcher _dispatcher;
    private readonly IUiTimer _streamingTimer;
    private readonly ILogger<ChatSessionViewModel> _logger;
    private readonly Func<bool, TranscriptProjectionRequest> _requestFactory;

    private TranscriptRenderState _currentState = EmptyState;
    private bool _hasPublishedState;
    private bool _streamingPublishPending;
    private bool _pendingAutoScroll;
    private DateTimeOffset _lastStreamingPublishAtUtc = DateTimeOffset.MinValue;
    private int _disposeStarted;

    internal ChatSessionViewModel(
        TranscriptChangeSignal transcriptSignal,
        ShellSelectionState selectionState,
        ConversationSessionCoordinator conversationSessions,
        ConversationRunCoordinator runs,
        IConversationInputCoordinator conversationInputs,
        TranscriptProjection projection,
        WorkspaceSelectorViewModel workspaces,
        ComposerViewModel composer,
        ConversationNavigationViewModel navigation,
        IUiDispatcher dispatcher,
        IUiTimerFactory timerFactory,
        ILogger<ChatSessionViewModel> logger)
    {
        ArgumentNullException.ThrowIfNull(transcriptSignal);
        ArgumentNullException.ThrowIfNull(selectionState);
        ArgumentNullException.ThrowIfNull(conversationSessions);
        ArgumentNullException.ThrowIfNull(runs);
        ArgumentNullException.ThrowIfNull(conversationInputs);
        ArgumentNullException.ThrowIfNull(projection);
        ArgumentNullException.ThrowIfNull(workspaces);
        ArgumentNullException.ThrowIfNull(composer);
        ArgumentNullException.ThrowIfNull(navigation);
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(timerFactory);
        ArgumentNullException.ThrowIfNull(logger);

        _transcriptSignal = transcriptSignal;
        _selectionState = selectionState;
        _conversationSessions = conversationSessions;
        _runs = runs;
        _conversationInputs = conversationInputs;
        _projection = projection;
        _workspaces = workspaces;
        _composer = composer;
        _navigation = navigation;
        _dispatcher = dispatcher;
        _logger = logger;
        _requestFactory = autoScroll => BuildProjectionRequest(
            autoScroll,
            selectionState,
            conversationSessions,
            runs,
            workspaces,
            composer,
            navigation);

        _streamingTimer = timerFactory.Create(StreamingPublishInterval);
        _streamingTimer.Tick += OnStreamingTimerTick;

        _transcriptSignal.PublishRequested += OnSignalPublishRequested;
        _runs.Changed += OnRunChanged;
        _conversationSessions.SelectedStateChanged += OnSelectedRuntimeChanged;
        _navigation.StateInvalidated += OnRelatedViewModelInvalidated;
        _composer.StateInvalidated += OnRelatedViewModelInvalidated;
        _workspaces.StateInvalidated += OnRelatedViewModelInvalidated;
        _selectionState.CapabilityRevisionChanged += OnCapabilityRevisionChanged;
    }

    internal ChatSessionViewModel(
        TranscriptProjection projection,
        IUiDispatcher dispatcher,
        IUiTimerFactory timerFactory,
        Func<bool, TranscriptProjectionRequest> requestFactory,
        ILogger<ChatSessionViewModel>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(projection);
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(timerFactory);
        ArgumentNullException.ThrowIfNull(requestFactory);

        _projection = projection;
        _dispatcher = dispatcher;
        _requestFactory = requestFactory;
        _logger = logger ?? NullLogger<ChatSessionViewModel>.Instance;

        _streamingTimer = timerFactory.Create(StreamingPublishInterval);
        _streamingTimer.Tick += OnStreamingTimerTick;
    }

    public event Action<TranscriptRenderState>? RenderStateChanged;

    public TranscriptRenderState CurrentState => _currentState;

    public bool HasPublishedState => _hasPublishedState;

    public IReadOnlyList<TranscriptRenderItem> Items => _currentState.Items;

    public bool IsBusy => _conversationSessions?.IsSelectedRunning ?? _currentState.IsBusy;

    public bool IsContinuation => IsBusy && (_conversationSessions?.IsSelectedContinuation ?? _currentState.IsContinuation);

    public string? ActivityText => IsBusy ? (_conversationSessions?.SelectedActivityText ?? _currentState.ActivityText) : null;

    public TranscriptLiveUsage? LiveUsage => IsBusy ? _conversationSessions?.SelectedLiveUsage : null;

    public int? CompactionTriggerTokens => _conversationSessions?.SelectedCompactionTriggerTokens;

    public TranscriptUsageSummary? Usage => _currentState.Usage;

    public TranscriptTodoPlan? Todo => _currentState.Todo;

    public void StopSelectedConversation()
    {
        if (_navigation?.SelectedConversation is not { } conversation || _runs is null || _conversationInputs is null)
        {
            return;
        }

        if (_runs.GetActiveRun(conversation.Id) is null)
        {
            return;
        }

        _ = StopDirectTurnAsync(conversation.Id);
    }

    public void RequestStreamingPublish(bool autoScroll)
    {
        if (Volatile.Read(ref _disposeStarted) != 0 || _dispatcher.IsShuttingDown)
        {
            return;
        }

        if (!_dispatcher.CheckAccess())
        {
            _dispatcher.Post(() => RequestStreamingPublish(autoScroll));
            return;
        }

        _streamingPublishPending = true;
        _pendingAutoScroll |= autoScroll;

        var elapsed = DateTimeOffset.UtcNow - _lastStreamingPublishAtUtc;
        if (!_streamingTimer.IsRunning && elapsed >= StreamingPublishInterval)
        {
            FlushStreamingPublish();
            return;
        }

        if (_streamingTimer.IsRunning)
        {
            return;
        }

        _streamingTimer.Interval = elapsed >= StreamingPublishInterval
            ? StreamingPublishInterval
            : StreamingPublishInterval - elapsed;
        _streamingTimer.Start();
    }

    public void PublishNow(bool autoScroll)
    {
        if (Volatile.Read(ref _disposeStarted) != 0 || _dispatcher.IsShuttingDown)
        {
            return;
        }

        if (!_dispatcher.CheckAccess())
        {
            _dispatcher.Post(() => PublishNow(autoScroll));
            return;
        }

        if (_streamingPublishPending)
        {
            _pendingAutoScroll |= autoScroll;
            FlushStreamingPublish();
            return;
        }

        Publish(_requestFactory(autoScroll));
    }

    public void Invalidate() => _projection.Invalidate();

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposeStarted, 1) != 0)
        {
            return;
        }

        _streamingTimer.Stop();
        _streamingTimer.Tick -= OnStreamingTimerTick;
        _streamingTimer.Dispose();

        if (_transcriptSignal is not null)
        {
            _transcriptSignal.PublishRequested -= OnSignalPublishRequested;
        }

        if (_runs is not null)
        {
            _runs.Changed -= OnRunChanged;
        }

        if (_conversationSessions is not null)
        {
            _conversationSessions.SelectedStateChanged -= OnSelectedRuntimeChanged;
        }

        if (_navigation is not null)
        {
            _navigation.StateInvalidated -= OnRelatedViewModelInvalidated;
        }

        if (_composer is not null)
        {
            _composer.StateInvalidated -= OnRelatedViewModelInvalidated;
        }

        if (_workspaces is not null)
        {
            _workspaces.StateInvalidated -= OnRelatedViewModelInvalidated;
        }

        if (_selectionState is not null)
        {
            _selectionState.CapabilityRevisionChanged -= OnCapabilityRevisionChanged;
        }

        _streamingPublishPending = false;
    }

    private async Task StopDirectTurnAsync(Guid conversationId)
    {
        if (_conversationInputs is not { } conversationInputs)
        {
            return;
        }

        try
        {
            await conversationInputs.StopAsync(conversationId);
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Failed to stop the input queue for {ConversationId}.", conversationId);
        }
    }

    private void OnSignalPublishRequested(bool immediate, bool autoScroll)
    {
        if (immediate)
        {
            PublishNow(autoScroll);
        }
        else
        {
            RequestStreamingPublish(autoScroll);
        }
    }

    private void OnRunChanged(ConversationRunChange _)
        => RunOnUi(() => PublishNow(false));

    private void OnSelectedRuntimeChanged()
        => RunOnUi(NotifyLivePropertiesChanged);

    private void OnRelatedViewModelInvalidated()
        => PublishNow(false);

    private void OnCapabilityRevisionChanged()
    {
        Invalidate();
        PublishNow(false);
    }

    private void OnStreamingTimerTick(object? sender, EventArgs e)
        => FlushStreamingPublish();

    private void FlushStreamingPublish()
    {
        _streamingTimer.Stop();
        if (Volatile.Read(ref _disposeStarted) != 0 || !_streamingPublishPending)
        {
            return;
        }

        var autoScroll = _pendingAutoScroll;
        _streamingPublishPending = false;
        _pendingAutoScroll = false;
        Publish(_requestFactory(autoScroll));
    }

    private void Publish(TranscriptProjectionRequest request)
    {
        var state = _projection.Build(request);
        if (state is not null)
        {
            _currentState = state;
            _hasPublishedState = true;
            RenderStateChanged?.Invoke(state);
            NotifyStatePropertiesChanged();
        }

        // Every publish - coalesced or immediate - starts the next coalescing window, so an
        // immediate first-delta publish cannot cascade into a burst of immediate publishes.
        _lastStreamingPublishAtUtc = DateTimeOffset.UtcNow;
    }

    private static TranscriptProjectionRequest BuildProjectionRequest(
        bool autoScroll,
        ShellSelectionState selectionState,
        ConversationSessionCoordinator conversationSessions,
        ConversationRunCoordinator runs,
        WorkspaceSelectorViewModel workspaces,
        ComposerViewModel composer,
        ConversationNavigationViewModel navigation)
    {
        var selectedAgent = composer.ResolveSelectedAgent();
        var transcript = conversationSessions.CaptureSelectedTranscript();
        var isBusy = conversationSessions.IsSelectedRunning;
        var isContinuation = isBusy && conversationSessions.IsSelectedContinuation;
        var activityText = isBusy ? conversationSessions.SelectedActivityText : null;
        var selectedConversationId = navigation.SelectedConversation?.Id;
        var runningConversationIds = runs.RunningConversationIds.ToHashSet();
        if (isBusy && selectedConversationId is { } selectedId)
        {
            runningConversationIds.Add(selectedId);
        }

        return new TranscriptProjectionRequest(
            transcript.Messages,
            transcript.Turns,
            transcript.ToolRuns,
            navigation.GetNavigationConversations(),
            workspaces.WorkspaceRoots,
            selectedConversationId,
            autoScroll,
            isBusy,
            activityText,
            selectedAgent.Mode.ToString().ToLowerInvariant(),
            selectedAgent.Id,
            selectedAgent.Name,
            selectionState.CapabilityRevision,
            composer.SelectedToolPermissionModeWire,
            isContinuation,
            transcript.Compactions,
            isBusy ? conversationSessions.SelectedLiveUsage : null,
            runningConversationIds,
            conversationSessions.SelectedCompactionTriggerTokens);
    }

    private void NotifyStatePropertiesChanged()
    {
        OnPropertyChanged(nameof(CurrentState));
        OnPropertyChanged(nameof(Items));
        OnPropertyChanged(nameof(Usage));
        OnPropertyChanged(nameof(Todo));
        NotifyLivePropertiesChanged();
    }

    private void NotifyLivePropertiesChanged()
    {
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(IsContinuation));
        OnPropertyChanged(nameof(ActivityText));
        OnPropertyChanged(nameof(LiveUsage));
        OnPropertyChanged(nameof(CompactionTriggerTokens));
        OnPropertyChanged(string.Empty);
    }

    private void RunOnUi(Action action)
    {
        if (Volatile.Read(ref _disposeStarted) != 0 || _dispatcher.IsShuttingDown)
        {
            return;
        }

        if (!_dispatcher.CheckAccess())
        {
            _dispatcher.Post(() =>
            {
                if (Volatile.Read(ref _disposeStarted) == 0)
                {
                    action();
                }
            });
            return;
        }

        action();
    }
}
