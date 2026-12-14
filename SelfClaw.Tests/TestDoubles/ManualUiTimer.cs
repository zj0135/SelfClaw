using SelfClaw.Core.Interfaces;

namespace SelfClaw.Tests.TestDoubles;

internal sealed class ManualUiTimer : IUiTimer
{
    private TimeSpan _interval;
    private bool _isRunning;
    private bool _disposed;

    public ManualUiTimer(TimeSpan interval)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(interval, TimeSpan.Zero);
        _interval = interval;
    }

    public TimeSpan Interval
    {
        get => _interval;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, TimeSpan.Zero);
            _interval = value;
        }
    }

    public bool IsRunning => _isRunning;

    public bool IsDisposed => _disposed;

    public int StartCount { get; private set; }

    public int StopCount { get; private set; }

    public event EventHandler? Tick;

    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _isRunning = true;
        StartCount++;
    }

    public void Stop()
    {
        _isRunning = false;
        StopCount++;
    }

    public bool FireTick()
    {
        if (_disposed || !_isRunning)
        {
            return false;
        }

        Tick?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _isRunning = false;
        Tick = null;
    }
}
