using Microsoft.Extensions.DependencyInjection;
using SelfClaw.Application.AgentActivity;
using SelfClaw.Application.Approvals;
using SelfClaw.Application.Attachments;
using SelfClaw.Application.ConversationInputs;
using SelfClaw.Application.Questions;
using SelfClaw.Application.Runtime;
using SelfClaw.Application.Settings;
using SelfClaw.Application.Workspace;
using SelfClaw.Core.Interfaces;

namespace SelfClaw.Application;

public static class ApplicationServiceCollectionExtensions
{
    public static IServiceCollection AddSelfClawApplication(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<DesktopSettingsJsonStore>();
        services.AddSingleton<AppearanceSettingsService>();
        services.AddSingleton<DirectCompressionSettingsService>();
        // Infrastructure 先注册了关闭压缩的默认策略；单服务解析取最后一次注册，这条覆盖它。
        services.AddSingleton<IDirectCompressionPolicySource>(serviceProvider =>
            serviceProvider.GetRequiredService<DirectCompressionSettingsService>());
        services.AddSingleton<NetworkProxySettingsService>();
        // 同上：覆盖 Infrastructure 注册的默认出口（本地直连）。
        services.AddSingleton<INetworkProxySource>(serviceProvider =>
            serviceProvider.GetRequiredService<NetworkProxySettingsService>());

        services.AddSingleton<ConversationWorkspaceService>();
        services.AddSingleton<WorkspaceToolsSettingsService>();
        // 同上：覆盖 Infrastructure 注册的默认 shell 偏好源（Windows PowerShell）。
        services.AddSingleton<IWorkspaceShellPreferenceSource>(serviceProvider =>
            serviceProvider.GetRequiredService<WorkspaceToolsSettingsService>());

        services.AddSingleton<AttachmentAppService>();
        services.AddSingleton<AttachmentMaintenanceHost>();
        services.AddHostedService(serviceProvider =>
            serviceProvider.GetRequiredService<AttachmentMaintenanceHost>());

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

        return services;
    }
}
