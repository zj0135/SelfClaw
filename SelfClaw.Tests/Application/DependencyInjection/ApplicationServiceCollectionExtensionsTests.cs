using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using SelfClaw.Application;
using SelfClaw.Application.Attachments;
using SelfClaw.Application.Settings;
using SelfClaw.Application.Workspace;
using SelfClaw.Core.Interfaces;
using SelfClaw.Core.Options;
using SelfClaw.Infrastructure;
using SelfClaw.Platform.Windows;
using SelfClaw.Tests.TestDoubles;

namespace SelfClaw.Tests.Application.DependencyInjection;

public sealed class ApplicationServiceCollectionExtensionsTests
{
    [Fact]
    public async Task AddSelfClawApplication_registers_phase_4a_services_and_policy_sources()
    {
        var root = Path.Combine(Path.GetTempPath(), "SelfClawTests", Guid.NewGuid().ToString("N"));
        var paths = StoragePathDefaults.Create(root, Path.Combine(root, "selfclaw.db"), Path.Combine(root, "secrets"));
        try
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSelfClawInfrastructure(paths);
            services.AddSelfClawWindowsPlatform();
            services.AddSingleton<IFileDialogService, FakeFileDialogService>();
            services.AddSelfClawApplication();
            await using var provider = services.BuildServiceProvider();

            var settingsStore = provider.GetRequiredService<DesktopSettingsJsonStore>();
            var appearance = provider.GetRequiredService<AppearanceSettingsService>();
            var compression = provider.GetRequiredService<DirectCompressionSettingsService>();
            var networkProxy = provider.GetRequiredService<NetworkProxySettingsService>();
            var workspaces = provider.GetRequiredService<ConversationWorkspaceService>();
            var workspaceTools = provider.GetRequiredService<WorkspaceToolsSettingsService>();
            var attachments = provider.GetRequiredService<AttachmentAppService>();
            var maintenanceHost = provider.GetRequiredService<AttachmentMaintenanceHost>();

            settingsStore.Should().NotBeNull();
            appearance.Should().NotBeNull();
            workspaces.Should().NotBeNull();
            attachments.Should().NotBeNull();
            provider.GetRequiredService<IDirectCompressionPolicySource>().Should().BeSameAs(compression);
            provider.GetRequiredService<INetworkProxySource>().Should().BeSameAs(networkProxy);
            provider.GetRequiredService<IWorkspaceShellPreferenceSource>().Should().BeSameAs(workspaceTools);
            provider.GetServices<IHostedService>().Should().Contain(maintenanceHost);
        }
        finally
        {
            SqliteTestPools.ClearFor(paths.DatabasePath);
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Application_assembly_only_references_core_and_allowed_abstractions()
    {
        var referenced = typeof(ApplicationServiceCollectionExtensions).Assembly
            .GetReferencedAssemblies()
            .Select(name => name.Name)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .ToArray();

        referenced.Should().Contain("SelfClaw.Core");
        referenced.Should().NotContain(name => name!.StartsWith("SelfClaw.Infrastructure", StringComparison.OrdinalIgnoreCase));
        referenced.Should().NotContain(name => name!.StartsWith("SelfClaw.Platform", StringComparison.OrdinalIgnoreCase));
        referenced.Should().NotContain(name => name!.StartsWith("SelfClaw.Desktop", StringComparison.OrdinalIgnoreCase));
        referenced.Should().NotContain(name => name!.StartsWith("System.Windows", StringComparison.OrdinalIgnoreCase));
        referenced.Should().NotContain(name => name!.StartsWith("Microsoft.Data.Sqlite", StringComparison.OrdinalIgnoreCase));
        referenced.Should().NotContain(name => name!.StartsWith("TickerQ", StringComparison.OrdinalIgnoreCase));
        referenced.Should().NotContain(name => name!.StartsWith("Microsoft.Extensions.AI", StringComparison.OrdinalIgnoreCase));
    }
}
