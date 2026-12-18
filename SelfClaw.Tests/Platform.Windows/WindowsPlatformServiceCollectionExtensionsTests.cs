using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using SelfClaw.Core.Interfaces;
using SelfClaw.Core.Options;
using SelfClaw.Infrastructure;
using SelfClaw.Platform.Windows;
using SelfClaw.Platform.Windows.Network;
using SelfClaw.Platform.Windows.Notifications;
using SelfClaw.Platform.Windows.Processes;
using SelfClaw.Platform.Windows.Security;
using SelfClaw.Platform.Windows.Terminal;
using SelfClaw.Platform.Windows.Windowing;

namespace SelfClaw.Tests.Platform.Windows;

public sealed class WindowsPlatformServiceCollectionExtensionsTests : IDisposable
{
    private readonly string _rootPath = Path.Combine(
        Path.GetTempPath(),
        "SelfClawTests",
        Guid.NewGuid().ToString("N"));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AddSelfClawWindowsPlatform_registers_all_windows_implementations_regardless_of_order(
        bool registerPlatformAfterInfrastructure)
    {
        var paths = StoragePathDefaults.Create(
            _rootPath,
            Path.Combine(_rootPath, "selfclaw.db"),
            Path.Combine(_rootPath, "secrets"));
        var services = new ServiceCollection();
        services.AddLogging();
        if (registerPlatformAfterInfrastructure)
        {
            services.AddSelfClawInfrastructure(paths);
            services.AddSelfClawWindowsPlatform();
        }
        else
        {
            services.AddSelfClawWindowsPlatform();
            services.AddSelfClawInfrastructure(paths);
        }

        await using var provider = services.BuildServiceProvider();

        provider.GetRequiredService<ISecretProtector>().Should().BeOfType<DpapiSecretProtector>();
        provider.GetRequiredService<ISystemProxyReader>().Should().BeOfType<WindowsSystemProxyReader>();
        provider.GetRequiredService<IProcessJobFactory>().Should().BeOfType<WindowsProcessJobFactory>();
        provider.GetRequiredService<IShellExecutableLocator>().Should().BeOfType<WindowsShellExecutableLocator>();
        provider.GetRequiredService<ITerminalSessionFactory>().Should().BeOfType<ConPtyTerminalSessionFactory>();
        provider.GetRequiredService<INativeWindowEffects>().Should().BeOfType<WindowsDwmEffects>();
        provider.GetRequiredService<INativeWindowActivation>().Should().BeOfType<WindowsForegroundActivation>();
        provider.GetRequiredService<IHostNotificationService>().Should().BeOfType<WindowsToastNotificationService>();
    }

    [Fact]
    public void Platform_and_infrastructure_assemblies_respect_phase3_boundaries()
    {
        var platformRefs = typeof(WindowsPlatformServiceCollectionExtensions).Assembly
            .GetReferencedAssemblies()
            .Select(name => name.Name ?? string.Empty)
            .ToArray();
        platformRefs.Should().NotContain(name =>
            name.StartsWith("System.Windows", StringComparison.OrdinalIgnoreCase)
            || name.Equals("PresentationFramework", StringComparison.OrdinalIgnoreCase)
            || name.Equals("PresentationCore", StringComparison.OrdinalIgnoreCase)
            || name.Equals("WindowsBase", StringComparison.OrdinalIgnoreCase));

        var infrastructureRefs = typeof(SelfClaw.Infrastructure.ServiceCollectionExtensions).Assembly
            .GetReferencedAssemblies()
            .Select(name => name.Name ?? string.Empty)
            .ToArray();
        infrastructureRefs.Should().NotContain(name =>
            name.Equals("System.Security.Cryptography.ProtectedData", StringComparison.OrdinalIgnoreCase)
            || name.Equals("Microsoft.Win32.Registry", StringComparison.OrdinalIgnoreCase)
            || name.Equals("CommunityToolkit.WinUI.Notifications", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("System.Windows", StringComparison.OrdinalIgnoreCase)
            || name.Equals("PresentationFramework", StringComparison.OrdinalIgnoreCase)
            || name.Equals("WindowsBase", StringComparison.OrdinalIgnoreCase));
    }

    public void Dispose()
    {
        if (Directory.Exists(_rootPath))
        {
            Directory.Delete(_rootPath, recursive: true);
        }
    }
}
