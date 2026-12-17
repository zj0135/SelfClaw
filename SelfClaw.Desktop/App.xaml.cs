using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SelfClaw.Application.Lifecycle;
using SelfClaw.Application.Notifications;
using SelfClaw.Application.Settings;
using SelfClaw.Core.Interfaces;
using SelfClaw.Core.Models;
using SelfClaw.Core.Options;
using SelfClaw.Desktop.Composition;
using SelfClaw.Desktop.Services.Lifecycle;
using SelfClaw.Desktop.Services.SystemTray;
using SelfClaw.Desktop.Services.WebView;
using SelfClaw.Desktop.Services.Windowing;
using SelfClaw.Infrastructure;
using SelfClaw.Infrastructure.Automation;
using SelfClaw.Platform.Windows.SingleInstance;
using Serilog;
using Serilog.Events;

namespace SelfClaw.Desktop;

public sealed partial class App : System.Windows.Application
{
    // 关闭流程最长等到 20 秒；这段时间里锁还握在退出的那个进程手里。后启动的进程在这儿
    // 等一下再自己接管，好过让这次双击什么都看不到。
    private static readonly TimeSpan PrimaryExitGrace = TimeSpan.FromSeconds(2);

    private IHost? _host;
    private AppLifecycleCoordinator? _lifecycle;
    private ISingleInstanceGuard? _singleInstance;
    private IHostNotificationService? _notificationService;
    private StoragePaths? _storagePaths;
    private int _isShowingUnhandledExceptionDialog;
    private bool _notificationActivationRegistered;
    private Task _startupTask = Task.CompletedTask;
    private bool _allowClose;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        _singleInstance = new WindowsSingleInstanceGuard();
        if (!_singleInstance.TryAcquire(TimeSpan.Zero) && !TryBecomePrimaryAfterSignal())
        {
            // 已经有主进程了：它那边的窗口正被叫出来，本进程不碰数据库、不建宿主，直接退出。
            _singleInstance.Dispose();
            _singleInstance = null;
            Shutdown();
            return;
        }

        _singleInstance.StartListening();
        _startupTask = StartAsync();
    }

    // 「有人又双击了桌面图标」的那一侧：先请现有实例把窗口亮出来；它要是在退出途中（关窗口到
    // 彻底退出有整段拆卸预算），锁很快就会放开，那就自己接管，绝不白点一次。
    private bool TryBecomePrimaryAfterSignal()
    {
        _singleInstance?.SignalPrimaryInstance();
        return _singleInstance?.TryAcquire(PrimaryExitGrace) ?? false;
    }

    private void RegisterSingleInstanceActivation()
        => _singleInstance?.SetActivationHandler(DispatchSecondInstanceActivation);

    private void DispatchSecondInstanceActivation()
    {
        // 关闭中收到请求无处可去：别把一个正在拆的窗口又 Show 回来。
        if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished)
        {
            return;
        }

        try
        {
            _ = Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() => _ = ActivateFromSecondInstanceAsync()));
        }
        catch (InvalidOperationException)
        {
            // 调度器刚好在这一刻关闭，同上一行。
        }
    }

    // 第二实例已经在退出，这里只负责把主窗口叫到前面（隐藏到托盘、最小化、被别的窗口压住都要复原）。
    private async Task ActivateFromSecondInstanceAsync()
    {
        if (_host is null || _lifecycle?.IsShuttingDown == true)
        {
            return;
        }

        try
        {
            await _host.Services.GetRequiredService<NotificationActivationCoordinator>().ActivateAsync();
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception exception)
        {
            Log.Warning(exception, "Failed to activate the main window for a second launch.");
        }
    }

    private async Task StartAsync()
    {
        _storagePaths = StoragePathDefaults.CreateDefault();
        ConfigureLogging(_storagePaths);
        RegisterGlobalExceptionHandlers();

        try
        {
            ThemeMode = ThemeMode.System;

            var builder = Host.CreateApplicationBuilder();
            builder.Logging.ClearProviders();
            builder.Services.AddSerilog(Log.Logger, dispose: false);
            builder.Services.AddSelfClawDesktopHost(_storagePaths, Dispatcher);
            _host = builder.Build();
            _host.Services.ValidateSelfClawDesktopHost();

            var shellHook = _host.Services.GetRequiredService<WpfShellShutdownHook>();
            shellHook.AttachAppCallbacks(UnregisterNotificationActivation, StopWpfShell);
            _lifecycle = _host.Services.GetRequiredService<AppLifecycleCoordinator>();

            _host.UseSelfClawAutomationScheduling();

            Log.Information("SelfClaw starting. LogsDirectory={LogsDirectory}", _storagePaths.LogsDirectory);

            await _host.Services.InitializeSelfClawInfrastructureAsync();
            // 必须在窗口显示之前：MainWindow.OnSourceInitialized 要同步读缓存来定标题栏明暗，
            // 晚一步深色用户就会看到标题栏先白一下。
            await _host.Services.GetRequiredService<AppearanceSettingsService>().GetAsync();
            // 代理设置必须在第一个回合之前加载：HTTP handler 与子进程启动都只读缓存快照，晚一步用户
            // 保存过的自定义出口会被静默忽略（回落到本地直连）。
            await _host.Services.GetRequiredService<NetworkProxySettingsService>().GetAsync();
            var mainWindow = _host.Services.GetRequiredService<MainWindow>();
            RegisterNotificationActivation(_host.Services.GetRequiredService<IHostNotificationService>());
            await _host.StartAsync();
            var systemTrayService = _host.Services.GetRequiredService<SystemTrayService>();
            systemTrayService.RegisterMainWindow(mainWindow);
            var windowTarget = _host.Services.GetRequiredService<WpfMainWindowShellTarget>();
            windowTarget.Attach(mainWindow);
            shellHook.AttachRuntimeShell(
                _host.Services.GetRequiredService<WebViewMessageRouter>(),
                systemTrayService,
                windowTarget);
            MainWindow = mainWindow;
            mainWindow.Closing += OnMainWindowClosing;
            mainWindow.Show();
            RegisterSingleInstanceActivation();
            await mainWindow.InitializeAsync();
        }
        catch (OperationCanceledException)
        {
            await ShutdownAfterStartupFailureAsync(-1);
            throw;
        }
        catch (Exception exception)
        {
            Log.Fatal(exception, "Application startup failed.");
            ShowFatalError("SelfClaw failed to start. The error was written to the log file.", exception.Message);
            await ShutdownAfterStartupFailureAsync(-1);
        }
    }

    internal Task RequestShutdownAsync()
    {
        if (_lifecycle is { } lifecycle)
        {
            return lifecycle.RequestShutdownAsync(_host, _startupTask, exitCode: 0);
        }

        StopWpfShell(0);
        return Task.CompletedTask;
    }

    private async Task ShutdownAfterStartupFailureAsync(int exitCode)
    {
        if (_lifecycle is { } lifecycle)
        {
            await lifecycle.ShutdownAfterStartupFailureAsync(_host, exitCode);
            _host = null;
            return;
        }

        UnregisterNotificationActivation();
        if (_host is IAsyncDisposable asyncHost)
        {
            await asyncHost.DisposeAsync();
        }
        else
        {
            _host?.Dispose();
        }

        _host = null;
        StopWpfShell(exitCode);
    }

    private void StopWpfShell(int exitCode)
    {
        _allowClose = true;
        Shutdown(exitCode);
    }

    private async void OnMainWindowClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_allowClose) return;
        e.Cancel = true;
        // Teardown outlives the window: a stdio MCP server still gets its exit grace period after this
        // point, and the host keeps stopping services that the window must not observe. Hiding now is
        // what makes the click feel instant, and it stops a second click from reaching a shell that is
        // already shutting down.
        if (sender is Window window)
        {
            window.Hide();
        }

        await RequestShutdownAsync();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        UnregisterNotificationActivation();
        UnregisterGlobalExceptionHandlers();
        if (_lifecycle is { IsShutdownCompleted: false })
        {
            Log.Error("Desktop exited before asynchronous shutdown completed.");
            _lifecycle.RunEmergencyCleanup();
        }

        // 单例锁留到最后一刻：拆卸期间第二次双击应当被引导到这里，而不是拉起第二套宿主。
        _singleInstance?.Dispose();
        _singleInstance = null;
        Log.CloseAndFlush();
        base.OnExit(e);
    }

    private void RegisterGlobalExceptionHandlers()
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
        AppDomain.CurrentDomain.UnhandledException += OnCurrentDomainUnhandledException;
    }

    private void UnregisterGlobalExceptionHandlers()
    {
        DispatcherUnhandledException -= OnDispatcherUnhandledException;
        TaskScheduler.UnobservedTaskException -= OnUnobservedTaskException;
        AppDomain.CurrentDomain.UnhandledException -= OnCurrentDomainUnhandledException;
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Error(e.Exception, "Unhandled dispatcher exception.");
        e.Handled = true;
        if (_lifecycle?.IsShuttingDown == true && e.Exception is OperationCanceledException) return;
        ShowUnhandledExceptionDialog("An unexpected UI error was written to the log file.", e.Exception.Message);
    }

    private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        Log.Error(e.Exception, "Unobserved task exception.");
        e.SetObserved();
    }

    private static void OnCurrentDomainUnhandledException(object? sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception exception)
        {
            Log.Fatal(exception, "Unhandled AppDomain exception. IsTerminating={IsTerminating}", e.IsTerminating);
            return;
        }

        Log.Fatal(
            "Unhandled AppDomain exception. IsTerminating={IsTerminating}. ExceptionObject={ExceptionObject}",
            e.IsTerminating,
            e.ExceptionObject);
    }

    private void ShowUnhandledExceptionDialog(string summary, string details)
    {
        if (Interlocked.Exchange(ref _isShowingUnhandledExceptionDialog, 1) != 0)
        {
            return;
        }

        try
        {
            System.Windows.MessageBox.Show(
                BuildUserFacingErrorMessage(summary, details),
                "SelfClaw",
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Error);
        }
        finally
        {
            Interlocked.Exchange(ref _isShowingUnhandledExceptionDialog, 0);
        }
    }

    private void ShowFatalError(string summary, string details)
    {
        System.Windows.MessageBox.Show(
            BuildUserFacingErrorMessage(summary, details),
            "SelfClaw",
            System.Windows.MessageBoxButton.OK,
            System.Windows.MessageBoxImage.Error);
    }

    private string BuildUserFacingErrorMessage(string summary, string details)
    {
        var builder = new StringBuilder();
        builder.AppendLine(summary);

        if (!string.IsNullOrWhiteSpace(details))
        {
            builder.AppendLine();
            builder.AppendLine(details.Trim());
        }

        var logsDirectory = _storagePaths?.LogsDirectory;
        if (!string.IsNullOrWhiteSpace(logsDirectory))
        {
            builder.AppendLine();
            builder.AppendLine($"Log directory: {logsDirectory}");
        }

        return builder.ToString();
    }

    private static void ConfigureLogging(StoragePaths storagePaths)
    {
        Directory.CreateDirectory(storagePaths.LogsDirectory);

        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Debug()
            .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
            .MinimumLevel.Override("System", LogEventLevel.Warning)
            .Enrich.FromLogContext()
            .Enrich.WithProperty("Application", "SelfClaw")
            .WriteTo.File(
                Path.Combine(storagePaths.LogsDirectory, "selfclaw-.log"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 31,
                shared: true,
                encoding: new UTF8Encoding(false),
                outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] ({SourceContext}) {Message:lj}{NewLine}{Exception}")
            .CreateLogger();
    }

    private void RegisterNotificationActivation(IHostNotificationService notificationService)
    {
        if (_notificationActivationRegistered)
        {
            return;
        }

        _notificationService = notificationService;
        _notificationService.Activated += OnNotificationActivated;
        _notificationActivationRegistered = true;
    }

    private void UnregisterNotificationActivation()
    {
        if (!_notificationActivationRegistered || _notificationService is null)
        {
            return;
        }

        _notificationService.Activated -= OnNotificationActivated;
        _notificationService = null;
        _notificationActivationRegistered = false;
    }

    private async void OnNotificationActivated(object? sender, HostNotificationActivation activation)
    {
        if (_host is null || _lifecycle?.IsShuttingDown == true)
        {
            return;
        }

        try
        {
            var activationCoordinator = _host.Services.GetRequiredService<NotificationActivationCoordinator>();
            await activationCoordinator.HandleActivationAsync(activation);
        }
        catch (Exception exception)
        {
            Log.Warning(exception, "Failed to process a host notification activation.");
        }
    }
}
