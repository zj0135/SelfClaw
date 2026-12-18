using System.Windows.Threading;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using SelfClaw.Application.Agents;
using SelfClaw.Application.Agents.Definitions;
using SelfClaw.Application.Attachments;
using SelfClaw.Application.Automation;
using SelfClaw.Application.ConversationInputs;
using SelfClaw.Application.Extensions;
using SelfClaw.Application.ImageGeneration;
using SelfClaw.Application.Lifecycle;
using SelfClaw.Application.Notifications;
using SelfClaw.Application.Runtime;
using SelfClaw.Application.Settings;
using SelfClaw.Application.Subagents;
using SelfClaw.Application.Terminal;
using SelfClaw.Application.Workspace;
using SelfClaw.Core.Interfaces;
using SelfClaw.Core.Options;
using SelfClaw.Desktop.Composition;
using SelfClaw.Desktop.Services.Automation;
using SelfClaw.Desktop.Services.ConversationInputs;
using SelfClaw.Desktop.Services.Dialogs;
using SelfClaw.Desktop.Services.ImageGeneration;
using SelfClaw.Desktop.Services.Lifecycle;
using SelfClaw.Desktop.Services.Threading;
using SelfClaw.Desktop.Services.WebView;
using SelfClaw.Infrastructure.Data.Sqlite.Repositories;
using SelfClaw.Infrastructure.Extensions.Skills;
using SelfClaw.Platform.Windows.Notifications;
using SelfClaw.Platform.Windows.Processes;
using SelfClaw.Platform.Windows.Security;
using SelfClaw.Platform.Windows.Terminal;
using SelfClaw.Platform.Windows.Windowing;
using SelfClaw.Presentation.Activities;
using SelfClaw.Presentation.Approvals;
using SelfClaw.Presentation.ConversationInputs;
using SelfClaw.Presentation.Questions;
using SelfClaw.Presentation.Shell;
using SelfClaw.Presentation.Terminal;
using SelfClaw.Presentation.Transcript;
using SelfClaw.Presentation.Workspace;
using SelfClaw.Tests.TestDoubles;

namespace SelfClaw.Tests.Desktop.Composition;

/// <summary>
/// Verifies that the unified desktop composition root wires Infrastructure, Windows platform,
/// Application, and WPF shell services cleanly with zero implicit fallback overrides.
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
                services.AddSelfClawDesktopHost(paths, Dispatcher.CurrentDispatcher);
                await using var provider = services.BuildServiceProvider();
                provider.ValidateSelfClawDesktopHost();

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
                provider.GetRequiredService<AppLifecycleCoordinator>().Should().NotBeNull();
                provider.GetServices<IShellShutdownHook>().Should().ContainSingle().Which.Should().BeOfType<WpfShellShutdownHook>();
                provider.GetRequiredService<NotificationActivationCoordinator>().Should().NotBeNull();
                provider.GetRequiredService<TerminalSessionController>().Should().NotBeNull();
                provider.GetRequiredService<ExtensionWorkbenchService>().Should().NotBeNull();

                var shell = provider.GetRequiredService<ShellViewModel>();
                shell.Workspaces.Should().BeSameAs(provider.GetRequiredService<WorkspaceSelectorViewModel>());
                shell.Navigation.Should().BeSameAs(provider.GetRequiredService<ConversationNavigationViewModel>());
                shell.ChatSession.Should().BeSameAs(provider.GetRequiredService<ChatSessionViewModel>());
                shell.Composer.Should().BeSameAs(provider.GetRequiredService<ComposerViewModel>());
                provider.GetRequiredService<IWorkspaceSelectionController>().Should().BeSameAs(shell.Workspaces);
                provider.GetRequiredService<IActivityPanelScopeSource>().Should().BeSameAs(shell.Navigation);
                provider.GetRequiredService<ToolApprovalViewModel>().Should().NotBeNull();
                provider.GetRequiredService<UserQuestionViewModel>().Should().NotBeNull();
                provider.GetRequiredService<ConversationQueueViewModel>().Should().NotBeNull();
                provider.GetRequiredService<ActivityPanelViewModel>().Should().NotBeNull();
                provider.GetRequiredService<TerminalPaneViewModel>().Should().NotBeNull();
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
                services.AddSelfClawDesktopHost(paths, Dispatcher.CurrentDispatcher);
                await using var provider = services.BuildServiceProvider();
                provider.ValidateSelfClawDesktopHost();

                var bridge = provider.GetRequiredService<AutomationBridge>();
                bridge.Should().NotBeNull();
                provider.GetRequiredService<AutomationWorkbenchService>().Should().NotBeNull();
                provider.GetRequiredService<AutomationChangeNotifier>().Should().NotBeNull();
                provider.GetRequiredService<AutomationSchedulerHost>().Should().NotBeNull();
                provider.GetRequiredService<WebViewMessageRouter>().Should().NotBeNull();
                await Task.CompletedTask;
            }
            finally
            {
                SqliteTestPools.ClearFor(paths.DatabasePath);
                if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
            }
        });

    /// <summary>
    /// Explicit composition disables Infrastructure's fallback policy sources so each policy
    /// contract has exactly one registration backed by Application settings, eliminating the old
    /// order-dependent "last registration wins" override.
    /// </summary>
    [Fact]
    public Task Desktop_host_registers_single_settings_backed_policy_sources_and_subagent_coordination()
        => WpfDispatcherTest.RunAsync(async () =>
        {
            var root = Path.Combine(Path.GetTempPath(), "SelfClawTests", Guid.NewGuid().ToString("N"));
            var paths = StoragePathDefaults.Create(root, Path.Combine(root, "selfclaw.db"), Path.Combine(root, "secrets"));
            try
            {
                var services = new ServiceCollection();
                services.AddLogging();
                services.AddSelfClawDesktopHost(paths, Dispatcher.CurrentDispatcher);
                await using var provider = services.BuildServiceProvider();
                provider.ValidateSelfClawDesktopHost();

                provider.GetServices<IDirectCompressionPolicySource>().Should().ContainSingle()
                    .Which.Should().BeSameAs(provider.GetRequiredService<DirectCompressionSettingsService>());
                provider.GetServices<INetworkProxySource>().Should().ContainSingle()
                    .Which.Should().BeSameAs(provider.GetRequiredService<NetworkProxySettingsService>());
                provider.GetServices<IWorkspaceShellPreferenceSource>().Should().ContainSingle()
                    .Which.Should().BeSameAs(provider.GetRequiredService<WorkspaceToolsSettingsService>());
                provider.GetServices<ISubagentTaskCoordinator>().Should().ContainSingle()
                    .Which.Should().BeSameAs(provider.GetRequiredService<SubagentTaskCoordinator>());
                provider.GetServices<ISubagentDefinitionCatalog>().Should().ContainSingle()
                    .Which.Should().BeSameAs(provider.GetRequiredService<SubagentDefinitionCatalog>());
                provider.GetServices<IAgentRuntimeDefinitionSource>().Should().ContainSingle()
                    .Which.Should().BeSameAs(provider.GetRequiredService<AgentSettingsService>());
                await Task.CompletedTask;
            }
            finally
            {
                SqliteTestPools.ClearFor(paths.DatabasePath);
                if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
            }
        });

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
                services.AddSelfClawDesktopHost(paths, Dispatcher.CurrentDispatcher);
                await using var provider = services.BuildServiceProvider();
                provider.ValidateSelfClawDesktopHost();

                var imageService = provider.GetRequiredService<IImageGenerationService>();
                imageService.GetModelCapabilities("gpt-image-2.5-flare").MaxCount.Should().Be(10);
                provider.GetRequiredService<ImageGenerationWorkbenchService>().Should().NotBeNull();
                provider.GetRequiredService<ImageGenerationBridge>().Should().NotBeNull();
                provider.GetRequiredService<IMediaAssetUriResolver>().Should().BeOfType<WebViewVirtualHostAssetResolver>();
                provider.GetRequiredService<TranscriptProjection>().Should().NotBeNull();
                provider.GetRequiredService<ITranscriptProjectionFactory>().Create().Should().NotBeNull();
                provider.GetRequiredService<ActivityPanelProjection>().Should().NotBeNull();
                provider.GetRequiredService<ActivityPanelSnapshotBuilder>().Should().NotBeNull();
                await Task.CompletedTask;
            }
            finally
            {
                SqliteTestPools.ClearFor(paths.DatabasePath);
                if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
            }
        });
}
