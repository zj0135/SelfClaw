using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SelfClaw.Application.AgentActivity;
using SelfClaw.Application.Agents;
using SelfClaw.Application.Approvals;
using SelfClaw.Application.Attachments;
using SelfClaw.Application.ConversationInputs;
using SelfClaw.Application.Runtime;
using SelfClaw.Application.Subagents;
using SelfClaw.Application.Workspace;
using SelfClaw.Core.Interfaces;
using SelfClaw.Presentation.Activities;
using SelfClaw.Presentation.Approvals;
using SelfClaw.Presentation.ConversationInputs;
using SelfClaw.Presentation.Questions;
using SelfClaw.Presentation.Shell;
using SelfClaw.Presentation.Terminal;
using SelfClaw.Presentation.Transcript;
using SelfClaw.Presentation.Workspace;

namespace SelfClaw.Presentation;

public static class PresentationServiceCollectionExtensions
{
    public static IServiceCollection AddSelfClawPresentation(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<TranscriptProjection>();
        services.AddSingleton<ITranscriptProjectionFactory, TranscriptProjectionFactory>();
        services.AddSingleton<ActivityPanelProjection>();
        services.AddSingleton<ActivityPanelSnapshotBuilder>();

        services.AddSingleton(_ => new ShellSelectionState());
        services.AddSingleton(_ => new TranscriptChangeSignal());
        services.AddSingleton<ITranscriptChangeSink>(serviceProvider =>
            serviceProvider.GetRequiredService<TranscriptChangeSignal>());

        AddShellViewModels(services);
        AddLivePanelViewModels(services);

        return services;
    }

    private static void AddShellViewModels(IServiceCollection services)
    {
        services.AddSingleton(serviceProvider => new WorkspaceSelectorViewModel(
            serviceProvider.GetRequiredService<ConversationWorkspaceService>(),
            serviceProvider.GetRequiredService<ShellSelectionState>(),
            serviceProvider.GetService<IFileDialogService>(),
            serviceProvider.GetService<IUiDispatcher>()));
        services.AddSingleton<IWorkspaceSelectionController>(serviceProvider =>
            serviceProvider.GetRequiredService<WorkspaceSelectorViewModel>());

        services.AddSingleton(serviceProvider => new ComposerViewModel(
            serviceProvider.GetRequiredService<AgentSettingsService>(),
            serviceProvider.GetRequiredService<ConversationRunCoordinator>(),
            serviceProvider.GetRequiredService<IConversationInputCoordinator>(),
            serviceProvider.GetRequiredService<ConversationWorkspaceService>(),
            serviceProvider.GetRequiredService<IConversationRepository>(),
            serviceProvider.GetRequiredService<WorkspaceSelectorViewModel>(),
            serviceProvider.GetRequiredService<ShellSelectionState>(),
            serviceProvider.GetRequiredService<ILogger<ComposerViewModel>>(),
            serviceProvider.GetService<IUiDispatcher>(),
            serviceProvider.GetService<AttachmentAppService>(),
            serviceProvider.GetService<IMediaAssetUriResolver>()));

        services.AddSingleton(serviceProvider => new ConversationNavigationViewModel(
            serviceProvider.GetRequiredService<IConversationRepository>(),
            serviceProvider.GetRequiredService<ConversationSessionCoordinator>(),
            serviceProvider.GetRequiredService<AgentActivityCoordinator>(),
            serviceProvider.GetRequiredService<ConversationDeletionService>(),
            serviceProvider.GetRequiredService<ConversationTitleService>(),
            serviceProvider.GetRequiredService<WorkspaceSelectorViewModel>(),
            serviceProvider.GetRequiredService<ComposerViewModel>(),
            serviceProvider.GetRequiredService<ShellSelectionState>(),
            serviceProvider.GetRequiredService<ILogger<ConversationNavigationViewModel>>(),
            serviceProvider.GetService<IUiDispatcher>()));
        services.AddSingleton<IActivityPanelScopeSource>(serviceProvider =>
            serviceProvider.GetRequiredService<ConversationNavigationViewModel>());

        services.AddSingleton(serviceProvider => new ChatSessionViewModel(
            serviceProvider.GetRequiredService<TranscriptChangeSignal>(),
            serviceProvider.GetRequiredService<ShellSelectionState>(),
            serviceProvider.GetRequiredService<ConversationSessionCoordinator>(),
            serviceProvider.GetRequiredService<ConversationRunCoordinator>(),
            serviceProvider.GetRequiredService<IConversationInputCoordinator>(),
            serviceProvider.GetRequiredService<TranscriptProjection>(),
            serviceProvider.GetRequiredService<WorkspaceSelectorViewModel>(),
            serviceProvider.GetRequiredService<ComposerViewModel>(),
            serviceProvider.GetRequiredService<ConversationNavigationViewModel>(),
            serviceProvider.GetRequiredService<IUiDispatcher>(),
            serviceProvider.GetRequiredService<IUiTimerFactory>(),
            serviceProvider.GetRequiredService<ILogger<ChatSessionViewModel>>()));

        services.AddSingleton(serviceProvider => new ShellViewModel(
            serviceProvider.GetRequiredService<WorkspaceSelectorViewModel>(),
            serviceProvider.GetRequiredService<ConversationNavigationViewModel>(),
            serviceProvider.GetRequiredService<ChatSessionViewModel>(),
            serviceProvider.GetRequiredService<ComposerViewModel>(),
            serviceProvider.GetRequiredService<ShellSelectionState>(),
            serviceProvider.GetRequiredService<IExtensionStateChangeNotifier>(),
            serviceProvider.GetService<IUiDispatcher>()));
    }

    private static void AddLivePanelViewModels(IServiceCollection services)
    {
        services.AddSingleton(serviceProvider => new ToolApprovalViewModel(
            serviceProvider.GetRequiredService<ToolApprovalCoordinator>(),
            serviceProvider.GetRequiredService<AgentActivityCoordinator>(),
            serviceProvider.GetRequiredService<IUiDispatcher>(),
            serviceProvider.GetService<IHostNotificationService>()));

        services.AddSingleton<UserQuestionViewModel>();

        services.AddSingleton(serviceProvider => new ConversationQueueViewModel(
            serviceProvider.GetRequiredService<IConversationInputStore>(),
            serviceProvider.GetRequiredService<ConversationInputChangeNotifier>(),
            serviceProvider.GetRequiredService<ConversationRunCoordinator>(),
            serviceProvider.GetRequiredService<IUiDispatcher>(),
            serviceProvider.GetRequiredService<ILogger<ConversationQueueViewModel>>(),
            serviceProvider.GetService<ConversationInputService>()));

        services.AddSingleton(serviceProvider => new ActivityPanelViewModel(
            serviceProvider.GetRequiredService<SubagentActivityService>(),
            serviceProvider.GetRequiredService<ActivityPanelSnapshotBuilder>(),
            serviceProvider.GetRequiredService<IActivityPanelScopeSource>(),
            serviceProvider.GetRequiredService<IUiDispatcher>(),
            serviceProvider.GetRequiredService<ILogger<ActivityPanelViewModel>>(),
            serviceProvider.GetService<ISubagentTaskCoordinator>()));

        services.AddSingleton<TerminalPaneViewModel>();
    }
}
