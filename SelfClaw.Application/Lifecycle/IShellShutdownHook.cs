namespace SelfClaw.Application.Lifecycle;

/// <summary>
/// Shell-side shutdown hook allowing the UI shell (WPF/WebView2 or future Avalonia)
/// to participate in the 5-step shutdown order without exposing shell types to Application.
/// </summary>
public interface IShellShutdownHook
{
    /// <summary>
    /// Step 1 (Stop Admissions): immediately reject new shell/UI commands and return a task
    /// that completes once any already-in-flight shell dispatches have drained.
    /// </summary>
    Task StopAdmissionsAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Step 3 (Release UI): release UI callbacks, notification subscriptions, and shell-owned UI
    /// resources before the host service provider is disposed.
    /// </summary>
    void ReleaseUi();

    /// <summary>
    /// Step 5 (Stop Shell): stop the UI shell with the computed exit code.
    /// </summary>
    void StopShell(int exitCode);

    /// <summary>
    /// Synchronous last-resort fallback invoked only when the shell exits before asynchronous
    /// shutdown has finished (for example from WPF <c>App.OnExit</c>).
    /// </summary>
    void OnEmergencyCleanup();
}
