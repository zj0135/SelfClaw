namespace SelfClaw.Core.Interfaces;

/// <summary>
/// Enforces one primary process per interactive login session and forwards activation signals from
/// secondary launches. Constructed before the host DI container so secondary processes exit immediately
/// without touching storage or building services; the activation callback runs synchronously and the
/// shell is responsible for marshalling onto its UI thread.
/// </summary>
public interface ISingleInstanceGuard : IDisposable
{
    bool TryAcquire(TimeSpan timeout);

    void StartListening();

    void SetActivationHandler(Action onActivationRequested);

    bool SignalPrimaryInstance();
}
