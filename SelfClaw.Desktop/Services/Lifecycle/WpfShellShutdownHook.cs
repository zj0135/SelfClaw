using SelfClaw.Application.Lifecycle;
using SelfClaw.Desktop.Services.SystemTray;
using SelfClaw.Desktop.Services.WebView;
using SelfClaw.Desktop.Services.Windowing;

namespace SelfClaw.Desktop.Services.Lifecycle;

/// <summary>
/// WPF/WebView2 implementation of <see cref="IShellShutdownHook"/>. Keeps shell-owned resources
/// (<see cref="WebViewMessageRouter"/>, <see cref="SystemTrayService"/>,
/// <see cref="WpfMainWindowShellTarget"/>, notification subscription, and WPF <c>Shutdown</c>)
/// lazily attached until startup initializes them, so a startup failure never constructs the tray.
/// </summary>
internal sealed class WpfShellShutdownHook : IShellShutdownHook
{
    private WebViewMessageRouter? _router;
    private SystemTrayService? _systemTray;
    private WpfMainWindowShellTarget? _windowTarget;
    private Action? _releaseNotificationSubscriptions;
    private Action<int>? _stopShell;

    public void AttachAppCallbacks(Action releaseNotificationSubscriptions, Action<int> stopShell)
    {
        ArgumentNullException.ThrowIfNull(releaseNotificationSubscriptions);
        ArgumentNullException.ThrowIfNull(stopShell);
        Volatile.Write(ref _releaseNotificationSubscriptions, releaseNotificationSubscriptions);
        Volatile.Write(ref _stopShell, stopShell);
    }

    public void AttachRuntimeShell(
        WebViewMessageRouter router,
        SystemTrayService systemTray,
        WpfMainWindowShellTarget windowTarget)
    {
        ArgumentNullException.ThrowIfNull(router);
        ArgumentNullException.ThrowIfNull(systemTray);
        ArgumentNullException.ThrowIfNull(windowTarget);
        Volatile.Write(ref _router, router);
        Volatile.Write(ref _systemTray, systemTray);
        Volatile.Write(ref _windowTarget, windowTarget);
    }

    public Task StopAdmissionsAsync(CancellationToken cancellationToken)
    {
        Volatile.Read(ref _releaseNotificationSubscriptions)?.Invoke();
        var router = Volatile.Read(ref _router);
        return router is null ? Task.CompletedTask : router.StopAsync(cancellationToken);
    }

    public void ReleaseUi()
    {
        Volatile.Read(ref _releaseNotificationSubscriptions)?.Invoke();
        Volatile.Read(ref _windowTarget)?.Detach();
        Volatile.Read(ref _systemTray)?.Dispose();
    }

    public void StopShell(int exitCode)
        => Volatile.Read(ref _stopShell)?.Invoke(exitCode);

    public void OnEmergencyCleanup() => ReleaseUi();
}
