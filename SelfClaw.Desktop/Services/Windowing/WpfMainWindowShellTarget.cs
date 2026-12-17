using System.Windows;
using SelfClaw.Core.Interfaces;

namespace SelfClaw.Desktop.Services.Windowing;

/// <summary>
/// WPF shell adapter bridging the live <see cref="MainWindow"/> instance onto the platform-neutral
/// visibility and activation contracts without creating a circular DI dependency with notification
/// publishers constructed before the window.
/// </summary>
internal sealed class WpfMainWindowShellTarget : IMainWindowVisibilitySource, IShellActivationTarget
{
    private MainWindow? _mainWindow;

    public void Attach(MainWindow mainWindow)
    {
        ArgumentNullException.ThrowIfNull(mainWindow);
        Volatile.Write(ref _mainWindow, mainWindow);
    }

    public void Detach() => Volatile.Write(ref _mainWindow, null);

    public bool IsMainWindowVisible
    {
        get
        {
            var window = Volatile.Read(ref _mainWindow);
            if (window is null
                || window.Dispatcher.HasShutdownStarted
                || window.Dispatcher.HasShutdownFinished)
            {
                return false;
            }

            if (!window.Dispatcher.CheckAccess())
            {
                return window.Dispatcher.Invoke(() => IsVisibleOnUiThread(window));
            }

            return IsVisibleOnUiThread(window);
        }
    }

    public void RestoreMainWindow()
    {
        var window = Volatile.Read(ref _mainWindow);
        if (window is null
            || window.Dispatcher.HasShutdownStarted
            || window.Dispatcher.HasShutdownFinished)
        {
            return;
        }

        if (!window.Dispatcher.CheckAccess())
        {
            window.Dispatcher.Invoke(window.RestoreAndBringToFront);
            return;
        }

        window.RestoreAndBringToFront();
    }

    private static bool IsVisibleOnUiThread(Window window)
        => window.IsVisible
           && window.Visibility == Visibility.Visible
           && window.WindowState != WindowState.Minimized;
}
