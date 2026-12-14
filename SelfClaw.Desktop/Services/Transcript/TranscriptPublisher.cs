using SelfClaw.Core.Interfaces;
using SelfClaw.Desktop.Services.Transcript.Views;
using SelfClaw.Desktop.Services.Transcript.Abstractions;
using SelfClaw.Desktop.Services.WebView;

namespace SelfClaw.Desktop.Services.Transcript;

internal sealed class TranscriptPublisher : ITranscriptChangeSink, IDisposable
{
    private static readonly TimeSpan StreamingPublishInterval = TimeSpan.FromMilliseconds(120);

    private readonly TranscriptProjection _projection;
    private readonly TranscriptDelivery _delivery;
    private readonly IUiDispatcher _dispatcher;
    private readonly IUiTimer _streamingTimer;
    private Func<bool, TranscriptProjectionRequest>? _requestFactory;
    private bool _streamingPublishPending;
    private bool _pendingAutoScroll;
    private DateTimeOffset _lastStreamingPublishAtUtc = DateTimeOffset.MinValue;
    private int _disposeStarted;

    public TranscriptPublisher(
        TranscriptProjection projection,
        TranscriptDelivery delivery,
        IUiDispatcher dispatcher,
        IUiTimerFactory timerFactory)
    {
        ArgumentNullException.ThrowIfNull(projection);
        ArgumentNullException.ThrowIfNull(delivery);
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(timerFactory);
        _projection = projection;
        _delivery = delivery;
        _dispatcher = dispatcher;
        _streamingTimer = timerFactory.Create(StreamingPublishInterval);
        _streamingTimer.Tick += OnStreamingTimerTick;
    }

    public void Attach(Func<bool, TranscriptProjectionRequest> requestFactory)
    {
        ArgumentNullException.ThrowIfNull(requestFactory);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposeStarted) != 0, this);
        if (_requestFactory is not null)
        {
            throw new InvalidOperationException("A transcript projection source is already attached.");
        }

        _requestFactory = requestFactory;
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

        EnsureAttached();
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

        EnsureAttached();
        if (_streamingPublishPending)
        {
            _pendingAutoScroll |= autoScroll;
            FlushStreamingPublish();
            return;
        }

        Publish(CreateRequest(autoScroll));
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
        _requestFactory = null;
        _streamingPublishPending = false;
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
        Publish(CreateRequest(autoScroll));
    }

    private TranscriptProjectionRequest CreateRequest(bool autoScroll)
        => (_requestFactory ?? throw new InvalidOperationException("No transcript projection source is attached."))(
            autoScroll);

    private void EnsureAttached()
    {
        if (_requestFactory is null)
        {
            throw new InvalidOperationException("No transcript projection source is attached.");
        }
    }

    private void Publish(TranscriptProjectionRequest request)
    {
        var state = _projection.Build(request);
        if (state is not null)
        {
            _delivery.Publish(state);
        }

        // Every publish - coalesced or immediate - starts the next coalescing window, so an
        // immediate first-delta publish cannot cascade into a burst of immediate publishes.
        _lastStreamingPublishAtUtc = DateTimeOffset.UtcNow;
    }
}
