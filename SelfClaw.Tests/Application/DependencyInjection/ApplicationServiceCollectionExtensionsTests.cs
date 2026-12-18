using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using SelfClaw.Application;
using SelfClaw.Application.AgentActivity;
using SelfClaw.Application.Agents;
using SelfClaw.Application.Agents.Definitions;
using SelfClaw.Application.Approvals;
using SelfClaw.Application.Attachments;
using SelfClaw.Application.Automation;
using SelfClaw.Application.ConversationInputs;
using SelfClaw.Application.Extensions;
using SelfClaw.Application.ImageGeneration;
using SelfClaw.Application.Lifecycle;
using SelfClaw.Application.Notifications;
using SelfClaw.Application.Questions;
using SelfClaw.Application.Runtime;
using SelfClaw.Application.Settings;
using SelfClaw.Application.Subagents;
using SelfClaw.Application.Terminal;
using SelfClaw.Application.Workspace;
using SelfClaw.Core.Interfaces;
using SelfClaw.Core.Options;
using SelfClaw.Core.Storage;
using SelfClaw.Infrastructure;
using SelfClaw.Infrastructure.Agents.Direct.Context;
using SelfClaw.Infrastructure.Network;
using SelfClaw.Infrastructure.Tools.Workspace;
using SelfClaw.Platform.Windows;
using SelfClaw.Tests.TestDoubles;

namespace SelfClaw.Tests.Application.DependencyInjection;

public sealed class ApplicationServiceCollectionExtensionsTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AddSelfClawApplication_registers_all_phase_4_services_independent_of_infrastructure_order(
        bool registerInfrastructureFirst)
    {
        var root = Path.Combine(Path.GetTempPath(), "SelfClawTests", Guid.NewGuid().ToString("N"));
        var paths = StoragePathDefaults.Create(root, Path.Combine(root, "selfclaw.db"), Path.Combine(root, "secrets"));
        try
        {
            var services = new ServiceCollection();
            services.AddLogging();
            if (registerInfrastructureFirst)
            {
                services.AddSelfClawInfrastructure(options =>
                {
                    options.StoragePaths = paths;
                    options.RegisterDefaultPolicySources = false;
                    options.RequireSubagentCoordination = true;
                });
                services.AddSelfClawApplication();
            }
            else
            {
                services.AddSelfClawApplication();
                services.AddSelfClawInfrastructure(options =>
                {
                    options.StoragePaths = paths;
                    options.RegisterDefaultPolicySources = false;
                    options.RequireSubagentCoordination = true;
                });
            }

            services.AddSelfClawWindowsPlatform();
            RegisterShellStubs(services, paths);
            await using var provider = services.BuildServiceProvider();

            provider.ValidateSelfClawInfrastructureComposition();
            provider.ValidateSelfClawApplicationComposition();

            // Phase 4a
            var compression = provider.GetRequiredService<DirectCompressionSettingsService>();
            var networkProxy = provider.GetRequiredService<NetworkProxySettingsService>();
            var workspaceTools = provider.GetRequiredService<WorkspaceToolsSettingsService>();
            var maintenanceHost = provider.GetRequiredService<AttachmentMaintenanceHost>();
            provider.GetRequiredService<DesktopSettingsJsonStore>().Should().NotBeNull();
            provider.GetRequiredService<AppearanceSettingsService>().Should().NotBeNull();
            provider.GetRequiredService<ConversationWorkspaceService>().Should().NotBeNull();
            provider.GetRequiredService<AttachmentAppService>().Should().NotBeNull();
            provider.GetServices<IDirectCompressionPolicySource>().Should().ContainSingle().Which.Should().BeSameAs(compression);
            provider.GetServices<INetworkProxySource>().Should().ContainSingle().Which.Should().BeSameAs(networkProxy);
            provider.GetServices<IWorkspaceShellPreferenceSource>().Should().ContainSingle().Which.Should().BeSameAs(workspaceTools);

            // Phase 4b
            var titleService = provider.GetRequiredService<ConversationTitleService>();
            var inputService = provider.GetRequiredService<ConversationInputService>();
            var inputDispatcher = provider.GetRequiredService<ConversationInputDispatcher>();
            provider.GetRequiredService<ToolApprovalCoordinator>().Should().NotBeNull();
            provider.GetRequiredService<UserQuestionCoordinator>().Should().NotBeNull();
            provider.GetRequiredService<AgentActivityCoordinator>().Should().NotBeNull();
            provider.GetRequiredService<DesktopTurnFinalizer>().Should().NotBeNull();
            provider.GetRequiredService<ConversationTurnRecorder>().Should().NotBeNull();
            provider.GetRequiredService<IConversationCompletionNotifier>().Should().BeOfType<ConversationCompletionNotifier>();
            provider.GetRequiredService<ConversationRunCoordinator>().Should().NotBeNull();
            provider.GetRequiredService<IConversationTitleStarter>().Should().BeSameAs(titleService);
            provider.GetRequiredService<ConversationSessionCoordinator>().Should().NotBeNull();
            provider.GetRequiredService<ConversationTurnEngine>().Should().NotBeNull();
            provider.GetRequiredService<ConversationInputChangeNotifier>().Should().NotBeNull();
            provider.GetRequiredService<ConversationInputExecutionValidator>().Should().NotBeNull();
            provider.GetRequiredService<ConversationInputQueueService>().Should().NotBeNull();
            provider.GetRequiredService<IConversationInputCoordinator>().Should().BeSameAs(inputService);
            provider.GetRequiredService<ConversationDeletionService>().Should().NotBeNull();

            // Phase 4c
            var subagentCatalog = provider.GetRequiredService<SubagentDefinitionCatalog>();
            var agentSettings = provider.GetRequiredService<AgentSettingsService>();
            var subagentCoordinator = provider.GetRequiredService<SubagentTaskCoordinator>();
            var subagentActivity = provider.GetRequiredService<SubagentActivityService>();
            var subagentBackgroundHost = provider.GetRequiredService<SubagentTaskBackgroundHost>();
            var subagentDeliveryDispatcher = provider.GetRequiredService<SubagentDeliveryDispatcher>();
            var automationScheduler = provider.GetRequiredService<AutomationSchedulerHost>();

            provider.GetRequiredService<DesktopAgentDefinitionService>().Should().NotBeNull();
            provider.GetRequiredService<ISubagentDefinitionCatalog>().Should().BeSameAs(subagentCatalog);
            provider.GetRequiredService<IAgentRuntimeDefinitionSource>().Should().BeSameAs(agentSettings);
            provider.GetRequiredService<ISubagentTaskCoordinator>().Should().BeSameAs(subagentCoordinator);
            provider.GetRequiredService<ISubagentConversationLifecycle>().Should().BeSameAs(subagentCoordinator);
            provider.GetRequiredService<ISubagentActivityScopeController>().Should().BeSameAs(subagentActivity);
            provider.GetRequiredService<SubagentTaskExecutor>().Should().NotBeNull();
            provider.GetRequiredService<SubagentContinuationExecutor>().Should().NotBeNull();
            provider.GetRequiredService<IAutomationTaskService>().Should().BeOfType<AutomationTaskService>();
            provider.GetRequiredService<IAutomationRunExecutor>().Should().BeOfType<AutomationRunExecutor>();
            provider.GetRequiredService<IAutomationRunNotifier>().Should().BeOfType<AutomationRunNotifier>();
            provider.GetRequiredService<AutomationWorkbenchService>().Should().NotBeNull();
            provider.GetRequiredService<ExtensionWorkbenchService>().Should().NotBeNull();
            provider.GetRequiredService<ImageGenerationWorkbenchService>().Should().NotBeNull();
            provider.GetRequiredService<TerminalSessionController>().Should().NotBeNull();
            provider.GetRequiredService<NotificationActivationCoordinator>().Should().NotBeNull();
            provider.GetRequiredService<AppLifecycleCoordinator>().Should().NotBeNull();

            var hostedServices = provider.GetServices<IHostedService>().ToArray();
            hostedServices.Should().Contain(maintenanceHost);
            hostedServices.Should().Contain(inputDispatcher);
            hostedServices.Should().Contain(subagentBackgroundHost);
            hostedServices.Should().Contain(subagentDeliveryDispatcher);
            hostedServices.Should().Contain(automationScheduler);
        }
        finally
        {
            SqliteTestPools.ClearFor(paths.DatabasePath);
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task ValidateSelfClawInfrastructureComposition_fails_fast_when_policy_sources_or_subagents_are_missing()
    {
        var root = Path.Combine(Path.GetTempPath(), "SelfClawTests", Guid.NewGuid().ToString("N"));
        var paths = StoragePathDefaults.Create(root, Path.Combine(root, "selfclaw.db"), Path.Combine(root, "secrets"));
        try
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSelfClawInfrastructure(options =>
            {
                options.StoragePaths = paths;
                options.RegisterDefaultPolicySources = false;
                options.RequireSubagentCoordination = true;
            });
            await using var provider = services.BuildServiceProvider();

            var validate = () => provider.ValidateSelfClawInfrastructureComposition();
            validate.Should().Throw<InvalidOperationException>()
                .WithMessage("*IDirectCompressionPolicySource*");
        }
        finally
        {
            SqliteTestPools.ClearFor(paths.DatabasePath);
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task ValidateSelfClawInfrastructureComposition_fails_fast_when_fallback_policy_source_is_registered()
    {
        var root = Path.Combine(Path.GetTempPath(), "SelfClawTests", Guid.NewGuid().ToString("N"));
        var paths = StoragePathDefaults.Create(root, Path.Combine(root, "selfclaw.db"), Path.Combine(root, "secrets"));
        try
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSelfClawInfrastructure(options =>
            {
                options.StoragePaths = paths;
                options.RegisterDefaultPolicySources = false;
                options.RequireSubagentCoordination = true;
            });
            services.AddSelfClawWindowsPlatform();
            services.AddSelfClawApplication();
            RegisterShellStubs(services, paths);
            // Simulate an accidental fallback registration creeping back in.
            services.AddSingleton<INetworkProxySource>(DefaultNetworkProxySource.Instance);
            await using var provider = services.BuildServiceProvider();

            var infraValidate = () => provider.ValidateSelfClawInfrastructureComposition();
            infraValidate.Should().Throw<InvalidOperationException>()
                .WithMessage("*DefaultNetworkProxySource*");

            var appValidate = () => provider.ValidateSelfClawApplicationComposition();
            appValidate.Should().Throw<InvalidOperationException>()
                .WithMessage("*INetworkProxySource*");
        }
        finally
        {
            SqliteTestPools.ClearFor(paths.DatabasePath);
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task ValidateSelfClawApplicationComposition_rejects_legacy_implicit_override_double_registration()
    {
        var root = Path.Combine(Path.GetTempPath(), "SelfClawTests", Guid.NewGuid().ToString("N"));
        var paths = StoragePathDefaults.Create(root, Path.Combine(root, "selfclaw.db"), Path.Combine(root, "secrets"));
        try
        {
            var services = new ServiceCollection();
            services.AddLogging();
            // Old implicit pattern: RegisterDefaultPolicySources left true, followed by AddSelfClawApplication().
            services.AddSelfClawInfrastructure(paths);
            services.AddSelfClawWindowsPlatform();
            services.AddSelfClawApplication();
            RegisterShellStubs(services, paths);
            await using var provider = services.BuildServiceProvider();

            var appValidate = () => provider.ValidateSelfClawApplicationComposition();
            appValidate.Should().Throw<InvalidOperationException>()
                .WithMessage("*RegisterDefaultPolicySources = false*");
        }
        finally
        {
            SqliteTestPools.ClearFor(paths.DatabasePath);
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task ValidateSelfClawInfrastructureComposition_fails_fast_when_subagent_coordinator_is_required_but_missing()
    {
        var root = Path.Combine(Path.GetTempPath(), "SelfClawTests", Guid.NewGuid().ToString("N"));
        var paths = StoragePathDefaults.Create(root, Path.Combine(root, "selfclaw.db"), Path.Combine(root, "secrets"));
        try
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSelfClawInfrastructure(options =>
            {
                options.StoragePaths = paths;
                options.RegisterDefaultPolicySources = true;
                options.RequireSubagentCoordination = true;
            });
            await using var provider = services.BuildServiceProvider();

            var validate = () => provider.ValidateSelfClawInfrastructureComposition();
            validate.Should().Throw<InvalidOperationException>()
                .WithMessage("*ISubagentTaskCoordinator*");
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
        referenced.Should().NotContain(name => name!.StartsWith("Presentation", StringComparison.OrdinalIgnoreCase));
        referenced.Should().NotContain(name => name!.Equals("WindowsBase", StringComparison.OrdinalIgnoreCase));
        referenced.Should().NotContain(name => name!.StartsWith("Microsoft.Web.WebView2", StringComparison.OrdinalIgnoreCase));
        referenced.Should().NotContain(name => name!.StartsWith("Microsoft.Data.Sqlite", StringComparison.OrdinalIgnoreCase));
        referenced.Should().NotContain(name => name!.StartsWith("TickerQ", StringComparison.OrdinalIgnoreCase));
        referenced.Should().NotContain(name => name!.StartsWith("Microsoft.Extensions.AI", StringComparison.OrdinalIgnoreCase));
    }

    private static void RegisterShellStubs(IServiceCollection services, StoragePaths paths)
    {
        services.AddSingleton<IUiDispatcher, ImmediateUiDispatcher>();
        services.AddSingleton<IUiTimerFactory, ManualUiTimerFactory>();
        services.AddSingleton<IFileDialogService, FakeFileDialogService>();
        services.AddSingleton<IMediaAssetUriResolver>(new LocalFileAssetUriResolver(paths));
        services.AddSingleton<ITranscriptChangeSink, NoOpTranscriptChangeSink>();
        services.AddSingleton<IShellActivationTarget, NoOpShellActivationTarget>();
        services.AddSingleton<IShellNavigationTarget, NoOpShellNavigationTarget>();
        services.AddSingleton<IAutomationScheduleRegistrar, NoOpAutomationScheduleRegistrar>();
    }

    private sealed class NoOpTranscriptChangeSink : ITranscriptChangeSink
    {
        public void RequestStreamingPublish(bool autoScroll) { }
        public void PublishNow(bool autoScroll) { }
    }

    private sealed class NoOpShellNavigationTarget : IShellNavigationTarget
    {
        public Task EnsureInitializedAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task OpenConversationAsync(Guid conversationId, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void NotifyConversationUnavailable(Guid conversationId, string errorMessage) { }
        public void OpenAutomationRun(Guid runId) { }
    }

    private sealed class NoOpAutomationScheduleRegistrar : IAutomationScheduleRegistrar
    {
        public Task UpsertCronAsync(Guid taskId, string cronExpression, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task UpsertOnceAsync(Guid taskId, DateTimeOffset scheduledForUtc, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task RemoveAsync(Guid taskId, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
