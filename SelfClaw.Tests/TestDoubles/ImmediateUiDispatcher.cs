using SelfClaw.Core.Interfaces;

namespace SelfClaw.Tests.TestDoubles;

internal sealed class ImmediateUiDispatcher : IUiDispatcher
{
    public bool IsShuttingDown { get; set; }

    public bool HasAccess { get; set; } = true;

    public bool CheckAccess() => HasAccess;

    public void VerifyAccess()
    {
        if (!HasAccess)
        {
            throw new InvalidOperationException("The calling thread cannot access this UI dispatcher.");
        }
    }

    public void Post(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (IsShuttingDown)
        {
            return;
        }

        action();
    }

    public Task InvokeAsync(Action action, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled(cancellationToken);
        }

        if (IsShuttingDown)
        {
            return Task.FromCanceled(new CancellationToken(canceled: true));
        }

        try
        {
            action();
            return Task.CompletedTask;
        }
        catch (OperationCanceledException exception) when (exception.CancellationToken == cancellationToken && cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled(cancellationToken);
        }
        catch (Exception exception)
        {
            return Task.FromException(exception);
        }
    }

    public Task<T> InvokeAsync<T>(Func<T> callback, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(callback);
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<T>(cancellationToken);
        }

        if (IsShuttingDown)
        {
            return Task.FromCanceled<T>(new CancellationToken(canceled: true));
        }

        try
        {
            return Task.FromResult(callback());
        }
        catch (OperationCanceledException exception) when (exception.CancellationToken == cancellationToken && cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<T>(cancellationToken);
        }
        catch (Exception exception)
        {
            return Task.FromException<T>(exception);
        }
    }
}
