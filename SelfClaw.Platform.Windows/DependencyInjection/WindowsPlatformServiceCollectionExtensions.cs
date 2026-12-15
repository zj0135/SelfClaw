using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using SelfClaw.Core.Interfaces;
using SelfClaw.Platform.Windows.Network;
using SelfClaw.Platform.Windows.Notifications;
using SelfClaw.Platform.Windows.Processes;
using SelfClaw.Platform.Windows.Security;
using SelfClaw.Platform.Windows.Terminal;
using SelfClaw.Platform.Windows.Windowing;

namespace SelfClaw.Platform.Windows;

public static class WindowsPlatformServiceCollectionExtensions
{
    public static IServiceCollection AddSelfClawWindowsPlatform(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.Replace(ServiceDescriptor.Singleton<ISecretProtector, DpapiSecretProtector>());
        services.Replace(ServiceDescriptor.Singleton<ISystemProxyReader, WindowsSystemProxyReader>());
        services.Replace(ServiceDescriptor.Singleton<IProcessJobFactory, WindowsProcessJobFactory>());
        services.Replace(ServiceDescriptor.Singleton<IShellExecutableLocator, WindowsShellExecutableLocator>());
        services.Replace(ServiceDescriptor.Singleton<ITerminalSessionFactory, ConPtyTerminalSessionFactory>());
        services.Replace(ServiceDescriptor.Singleton<INativeWindowEffects, WindowsDwmEffects>());
        services.Replace(ServiceDescriptor.Singleton<INativeWindowActivation, WindowsForegroundActivation>());
        services.Replace(ServiceDescriptor.Singleton<WindowsToastNotificationService>(serviceProvider =>
            new WindowsToastNotificationService(
                serviceProvider.GetService<ILogger<WindowsToastNotificationService>>(),
                serviceProvider.GetService<IMainWindowVisibilitySource>())));
        services.Replace(ServiceDescriptor.Singleton<IHostNotificationService>(serviceProvider =>
            serviceProvider.GetRequiredService<WindowsToastNotificationService>()));

        return services;
    }
}
