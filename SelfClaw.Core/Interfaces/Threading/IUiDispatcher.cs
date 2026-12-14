namespace SelfClaw.Core.Interfaces;

public interface IUiDispatcher
{
    bool IsShuttingDown { get; }

    bool CheckAccess();

    void VerifyAccess();

    void Post(Action action);

    Task InvokeAsync(Action action, CancellationToken cancellationToken = default);

    Task<T> InvokeAsync<T>(Func<T> callback, CancellationToken cancellationToken = default);
}
