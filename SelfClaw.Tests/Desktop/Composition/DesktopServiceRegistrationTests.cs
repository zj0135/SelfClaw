using SelfClaw.Application.ConversationInputs;
using System.Windows.Threading;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SelfClaw.Application;
using SelfClaw.Application.Attachments;
using SelfClaw.Application.Settings;
using SelfClaw.Application.Workspace;
using SelfClaw.Core.Interfaces;
using SelfClaw.Desktop.Composition;
using SelfClaw.Desktop.Services.Automation;
using SelfClaw.Desktop.Services.ConversationInputs;
using SelfClaw.Desktop.Services.Dialogs;
using SelfClaw.Application.Runtime;
using SelfClaw.Desktop.Services.Threading;
using SelfClaw.Infrastructure;
using SelfClaw.Infrastructure.Data.Sqlite.Repositories;
using SelfClaw.Infrastructure.Extensions.Skills;
using SelfClaw.Core.Options;
using SelfClaw.Platform.Windows;
using SelfClaw.Platform.Windows.Notifications;
using SelfClaw.Platform.Windows.Processes;
using SelfClaw.Platform.Windows.Security;
using SelfClaw.Platform.Windows.Terminal;
using SelfClaw.Platform.Windows.Windowing;
using SelfClaw.Tests.TestDoubles;

namespace SelfClaw.Tests.Desktop.Composition;

/// <summary>
/// The queue graph must resolve from the real composition root: the dispatcher, service, bridge,
/// publisher, deletion owner and the store contract all share one singleton wiring.
/// </summary>
public sealed class DesktopServiceRegistrationTests
{
    [Fact]
    public Task Desktop_registration_resolves_the_input_queue_graph()
        => WpfDispatcherTest.RunAsync(async () =>
        {
            var root = Path.Combine(Path.GetTempPath(), "SelfClawTests", Guid.NewGuid().ToString("N"));
            var paths = StoragePathDefaults.Create(root, Path.Combine(root, "selfclaw.db"), Path.Combine(root, "secrets"));
            try
            {
                var services = new ServiceCollection();
                services.AddLogging();
                services.AddSelfClawInfrastructure(paths);
                services.AddSelfClawWindowsPlatform();
                services.AddSelfClawApplication();
                services.AddSelfClawDesktop(Dispatcher.CurrentDispatcher);
                await using var provider = services.BuildServiceProvider();

                var store = provider.GetRequiredService<IConversationInputStore>();
                store.Should().BeOfType<SqliteConversationInputRepository>();
                provider.GetRequiredService<IUiDispatcher>().Should().BeOfType<WpfUiDispatcher>();
                provider.GetRequiredService<IUiTimerFactory>().Should().BeOfType<WpfUiTimerFactory>();
                provider.GetRequiredService<IFileDialogService>().Should().BeOfType<WpfFileDialogService>();
                provider.GetRequiredService<AttachmentAppService>().Should().NotBeNull();
                provider.GetRequiredService<AppearanceSettingsService>().Should().NotBeNull();
                provider.GetRequiredService<ConversationWorkspaceService>().Should().NotBeNull();
                provider.GetRequiredService<INetworkProxySource>().Should().BeSameAs(provider.GetRequiredService<NetworkProxySettingsService>());
                provider.GetRequiredService<IWorkspaceShellPreferenceSource>().Should().BeSameAs(provider.GetRequiredService<WorkspaceToolsSettingsService>());
                provider.GetRequiredService<ISecretProtector>().Should().BeOfType<DpapiSecretProtector>();
                provider.GetRequiredService<IProcessJobFactory>().Should().BeOfType<WindowsProcessJobFactory>();
                provider.GetRequiredService<IShellExecutableLocator>().Should().BeOfType<WindowsShellExecutableLocator>();
                provider.GetRequiredService<ITerminalSessionFactory>().Should().BeOfType<ConPtyTerminalSessionFactory>();
                provider.GetRequiredService<INativeWindowEffects>().Should().BeOfType<WindowsDwmEffects>();
                provider.GetRequiredService<INativeWindowActivation>().Should().BeOfType<WindowsForegroundActivation>();
                provider.GetRequiredService<IHostNotificationService>().Should().BeOfType<WindowsToastNotificationService>();
                provider.GetRequiredService<IConversationInputSchedulerStore>().Should().BeSameAs(store);
                provider.GetRequiredService<IConversationInputUpdateStore>().Should().BeSameAs(store);
                provider.GetRequiredService<IConversationInputRepository>().Should().BeSameAs(store);
                provider.GetRequiredService<IConversationInputSteeringStore>().Should().BeSameAs(store);
                provider.GetRequiredService<ISkillTokenDetector>().Should().BeOfType<SkillTokenParser>();

                provider.GetRequiredService<IConversationInputCoordinator>().Should().BeOfType<ConversationInputService>();
                provider.GetRequiredService<ConversationInputDispatcher>().Should().NotBeNull();
                provider.GetRequiredService<ConversationInputQueueService>().Should().NotBeNull();
                provider.GetRequiredService<ConversationInputBridge>().Should().NotBeNull();
                provider.GetRequiredService<ConversationInputPublisher>().Should().NotBeNull();
                provider.GetRequiredService<ConversationDeletionService>().Should().NotBeNull();
                await Task.CompletedTask;
            }
            finally
            {
                SqliteTestPools.ClearFor(paths.DatabasePath);
                if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
            }
        });

    [Fact]
    public Task Desktop_registration_resolves_the_automation_graph()
        => WpfDispatcherTest.RunAsync(async () =>
        {
            var root = Path.Combine(Path.GetTempPath(), "SelfClawTests", Guid.NewGuid().ToString("N"));
            var paths = StoragePathDefaults.Create(root, Path.Combine(root, "selfclaw.db"), Path.Combine(root, "secrets"));
            try
            {
                var services = new ServiceCollection();
                services.AddLogging();
                services.AddSelfClawInfrastructure(paths);
                services.AddSelfClawWindowsPlatform();
                services.AddSelfClawApplication();
                services.AddSelfClawDesktop(Dispatcher.CurrentDispatcher);
                await using var provider = services.BuildServiceProvider();

                var bridge = provider.GetRequiredService<AutomationBridge>();
                bridge.Should().NotBeNull();
                provider.GetRequiredService<AutomationChangeNotifier>().Should().NotBeNull();
                provider.GetRequiredService<AutomationSchedulerHost>().Should().NotBeNull();
                // The router factory takes the bridge; resolving it catches a broken automation branch wiring.
                provider.GetRequiredService<SelfClaw.Desktop.Services.WebView.WebViewMessageRouter>().Should().NotBeNull();
                await Task.CompletedTask;
            }
            finally
            {
                SqliteTestPools.ClearFor(paths.DatabasePath);
                if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
            }
        });

    /// <summary>
    /// Infrastructure registers compaction-off first and Desktop registers its settings-backed source
    /// afterwards; single-service resolution takes the last registration, so the order of the two
    /// composition calls is what makes compaction configurable at runtime. Getting this wrong would
    /// leave compaction silently disabled.
    /// </summary>
    [Fact]
    public Task Desktop_registration_overrides_the_disabled_compression_policy_source()
        => WpfDispatcherTest.RunAsync(async () =>
        {
            var root = Path.Combine(Path.GetTempPath(), "SelfClawTests", Guid.NewGuid().ToString("N"));
            var paths = StoragePathDefaults.Create(root, Path.Combine(root, "selfclaw.db"), Path.Combine(root, "secrets"));
            try
            {
                var services = new ServiceCollection();
                services.AddLogging();
                services.AddSelfClawInfrastructure(paths);
                services.AddSelfClawWindowsPlatform();
                services.AddSelfClawApplication();
                services.AddSelfClawDesktop(Dispatcher.CurrentDispatcher);
                await using var provider = services.BuildServiceProvider();

                var settingsService = provider.GetRequiredService<DirectCompressionSettingsService>();
                provider.GetServices<IDirectCompressionPolicySource>().Should().HaveCount(2);
                provider.GetRequiredService<IDirectCompressionPolicySource>().Should().BeSameAs(settingsService);
                await Task.CompletedTask;
            }
            finally
            {
                SqliteTestPools.ClearFor(paths.DatabasePath);
                if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
            }
        });

    /// <summary>
    /// The image workbench is wired through a factory because its constructor is internal; a
    /// mis-ordered registration (the factory needs <c>ISecretProtector</c>) must fail here rather than
    /// at the first render.
    /// </summary>
    [Fact]
    public Task Desktop_registration_resolves_the_image_generation_graph()
        => WpfDispatcherTest.RunAsync(async () =>
        {
            var root = Path.Combine(Path.GetTempPath(), "SelfClawTests", Guid.NewGuid().ToString("N"));
            var paths = StoragePathDefaults.Create(root, Path.Combine(root, "selfclaw.db"), Path.Combine(root, "secrets"));
            try
            {
                var services = new ServiceCollection();
                services.AddLogging();
                services.AddSelfClawInfrastructure(paths);
                services.AddSelfClawWindowsPlatform();
                services.AddSelfClawApplication();
                services.AddSelfClawDesktop(Dispatcher.CurrentDispatcher);
                await using var provider = services.BuildServiceProvider();

                var imageService = provider.GetRequiredService<IImageGenerationService>();
                imageService.GetModelCapabilities("gpt-image-2.5-flare").MaxCount.Should().Be(10);
                provider.GetRequiredService<SelfClaw.Desktop.Services.ImageGeneration.ImageGenerationBridge>().Should().NotBeNull();
                await Task.CompletedTask;
            }
            finally
            {
                SqliteTestPools.ClearFor(paths.DatabasePath);
                if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
            }
        });
}