using Microsoft.Extensions.DependencyInjection;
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

namespace SelfClaw.Application;

public static class ApplicationServiceCollectionExtensions
{
    public static IServiceCollection AddSelfClawApplication(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        AddSettingsAndWorkspace(services);
        AddAgents(services);
        AddRuntimeAndInputs(services);
        AddSubagents(services);
        services.AddSelfClawAutomationApplication();
        AddWorkbenchesAndLifecycle(services);

        return services;
    }

    public static IServiceCollection AddSelfClawAutomationApplication(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<AutomationRunCancellationRegistry>();
        services.AddSingleton<AutomationChangeNotifier>();
        services.AddSingleton<AutomationRunSnapshotSerializer>();
        services.AddSingleton<AutomationToolApprovalHandler>();
        services.AddSingleton<IAutomationRunNotifier, AutomationRunNotifier>();
        services.AddSingleton<IAutomationTaskService, AutomationTaskService>();
        services.AddSingleton<IAutomationRunExecutor, AutomationRunExecutor>();
        services.AddSingleton<AutomationSchedulerHost>();
        services.AddHostedService(serviceProvider =>
            serviceProvider.GetRequiredService<AutomationSchedulerHost>());
        services.AddSingleton<AutomationWorkbenchService>();

        return services;
    }

    /// <summary>
    /// Startup self-check verifying that host-owned policy sources and subagent/agent coordinators
    /// resolved cleanly to their Application implementations without duplicate or fallback registrations.
    /// </summary>
    public static void ValidateSelfClawApplicationComposition(this IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);

        ValidateSingleBoundService<IDirectCompressionPolicySource, DirectCompressionSettingsService>(services);
        ValidateSingleBoundService<INetworkProxySource, NetworkProxySettingsService>(services);
        ValidateSingleBoundService<IWorkspaceShellPreferenceSource, WorkspaceToolsSettingsService>(services);
        ValidateSingleBoundService<ISubagentTaskCoordinator, SubagentTaskCoordinator>(services);
        ValidateSingleBoundService<ISubagentDefinitionCatalog, SubagentDefinitionCatalog>(services);
        ValidateSingleBoundService<IAgentRuntimeDefinitionSource, AgentSettingsService>(services);
    }

    private static void AddSettingsAndWorkspace(IServiceCollection services)
    {
        services.AddSingleton<DesktopSettingsJsonStore>();
        services.AddSingleton<AppearanceSettingsService>();
        services.AddSingleton<DirectCompressionSettingsService>();
        services.AddSingleton<IDirectCompressionPolicySource>(serviceProvider =>
            serviceProvider.GetRequiredService<DirectCompressionSettingsService>());
        services.AddSingleton<NetworkProxySettingsService>();
        services.AddSingleton<INetworkProxySource>(serviceProvider =>
            serviceProvider.GetRequiredService<NetworkProxySettingsService>());

        services.AddSingleton<ConversationWorkspaceService>();
        services.AddSingleton<WorkspaceWorkbenchService>();
        services.AddSingleton<GitWorkspaceWorkbenchService>();
        services.AddSingleton<WorkspaceToolsSettingsService>();
        services.AddSingleton<IWorkspaceShellPreferenceSource>(serviceProvider =>
            serviceProvider.GetRequiredService<WorkspaceToolsSettingsService>());

        services.AddSingleton<AttachmentAppService>();
        services.AddSingleton<AttachmentMaintenanceHost>();
        services.AddHostedService(serviceProvider =>
            serviceProvider.GetRequiredService<AttachmentMaintenanceHost>());
    }

    private static void AddAgents(IServiceCollection services)
    {
        services.AddSingleton<DesktopAgentDefinitionService>();
        services.AddSingleton<SubagentDefinitionCatalog>();
        services.AddSingleton<ISubagentDefinitionCatalog>(serviceProvider =>
            serviceProvider.GetRequiredService<SubagentDefinitionCatalog>());
        services.AddSingleton<AgentSettingsService>();
        services.AddSingleton<IAgentRuntimeDefinitionSource>(serviceProvider =>
            serviceProvider.GetRequiredService<AgentSettingsService>());
    }

    private static void AddRuntimeAndInputs(IServiceCollection services)
    {
        services.AddSingleton<ToolApprovalCoordinator>();
        services.AddSingleton<UserQuestionCoordinator>();
        services.AddSingleton<AgentActivityCoordinator>();
        services.AddSingleton<DesktopTurnFinalizer>();
        services.AddSingleton<ConversationTurnRecorder>();
        services.AddSingleton<IConversationCompletionNotifier, ConversationCompletionNotifier>();
        services.AddSingleton<ConversationInputChangeNotifier>();
        services.AddSingleton<ConversationRunCoordinator>();
        services.AddSingleton<ConversationTitleService>();
        services.AddSingleton<IConversationTitleStarter>(serviceProvider =>
            serviceProvider.GetRequiredService<ConversationTitleService>());
        services.AddSingleton<ConversationSessionCoordinator>();
        services.AddSingleton<ConversationTurnEngine>();
        services.AddSingleton<ConversationInputExecutionValidator>();
        services.AddSingleton<ConversationInputDispatcher>();
        services.AddHostedService(serviceProvider =>
            serviceProvider.GetRequiredService<ConversationInputDispatcher>());
        services.AddSingleton<ConversationInputQueueService>();
        services.AddSingleton<ConversationInputService>();
        services.AddSingleton<IConversationInputCoordinator>(serviceProvider =>
            serviceProvider.GetRequiredService<ConversationInputService>());
        services.AddSingleton<ConversationDeletionService>();
    }

    private static void AddSubagents(IServiceCollection services)
    {
        services.AddSingleton<SubagentTaskSnapshotSerializer>();
        services.AddSingleton<SubagentCompletionBatchSerializer>();
        services.AddSingleton<SubagentTaskWakeSignal>();
        services.AddSingleton<SubagentTaskExecutionRegistry>();
        services.AddSingleton<SubagentActivityRegistry>();
        services.AddSingleton<SubagentActivityService>();
        services.AddSingleton<ISubagentActivityScopeController>(serviceProvider =>
            serviceProvider.GetRequiredService<SubagentActivityService>());
        services.AddSingleton<SubagentTaskCoordinator>();
        services.AddSingleton<ISubagentTaskCoordinator>(serviceProvider =>
            serviceProvider.GetRequiredService<SubagentTaskCoordinator>());
        services.AddSingleton<ISubagentConversationLifecycle>(serviceProvider =>
            serviceProvider.GetRequiredService<SubagentTaskCoordinator>());
        services.AddSingleton<SubagentTaskExecutor>();
        services.AddSingleton<SubagentTaskBackgroundHost>();
        services.AddHostedService(serviceProvider =>
            serviceProvider.GetRequiredService<SubagentTaskBackgroundHost>());
        services.AddSingleton<SubagentContinuationExecutor>();
        services.AddSingleton<SubagentDeliveryDispatcher>();
        services.AddHostedService(serviceProvider =>
            serviceProvider.GetRequiredService<SubagentDeliveryDispatcher>());
    }

    private static void AddWorkbenchesAndLifecycle(IServiceCollection services)
    {
        services.AddSingleton<ExtensionWorkbenchService>();
        services.AddSingleton<ImageGenerationWorkbenchService>();
        services.AddSingleton<TerminalSessionController>();
        services.AddSingleton<NotificationActivationCoordinator>();
        services.AddSingleton<AppLifecycleCoordinator>();
    }

    private static void ValidateSingleBoundService<TContract, TImplementation>(IServiceProvider services)
        where TContract : class
        where TImplementation : class, TContract
    {
        var expected = services.GetRequiredService<TImplementation>();
        var all = services.GetServices<TContract>().ToArray();
        if (all.Length != 1)
        {
            throw new InvalidOperationException(
                $"Startup composition check failed: expected exactly 1 registration for {typeof(TContract).Name} " +
                $"({typeof(TImplementation).Name}), found {all.Length}. " +
                "Configure AddSelfClawInfrastructure with RegisterDefaultPolicySources = false to eliminate implicit overrides.");
        }

        if (!ReferenceEquals(all[0], expected))
        {
            throw new InvalidOperationException(
                $"Startup composition check failed: {typeof(TContract).Name} resolved to {all[0].GetType().Name} " +
                $"instead of {typeof(TImplementation).Name}.");
        }
    }
}
