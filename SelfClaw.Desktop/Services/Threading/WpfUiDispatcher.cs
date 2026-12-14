using System.Windows.Threading;
using SelfClaw.Core.Interfaces;

namespace SelfClaw.Desktop.Services.Threading;

internal sealed class WpfUiDispatcher : IUiDispatcher
{
    private readonly Dispatcher _dispatcher;

    public WpfUiDispatcher(Dispatcher dispatcher)
    {
        ArgumentNullException.ThrowIfNull(dispatcher);
        _dispatcher = dispatcher;
    }

    public bool IsShuttingDown => _dispatcher.HasShutdownStarted || _dispatcher.HasShutdownFinished;

    public bool CheckAccess() => _dispatcher.CheckAccess();

    public void VerifyAccess() => _dispatcher.VerifyAccess();

    public void Post(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (IsShuttingDown)
        {
            return;
        }

        _ = _dispatcher.BeginInvoke(action);
    }

    public Task InvokeAsync(Action action, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        return _dispatcher.InvokeAsync(action, DispatcherPriority.Normal, cancellationToken).Task;
    }

    public Task<T> InvokeAsync<T>(Func<T> callback, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(callback);
        return _dispatcher.InvokeAsync(callback, DispatcherPriority.Normal, cancellationToken).Task;
    }
}
