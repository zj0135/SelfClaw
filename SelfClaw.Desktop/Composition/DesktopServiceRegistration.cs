using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SelfClaw.Application;
using SelfClaw.Application.Automation;
using SelfClaw.Application.Lifecycle;
using SelfClaw.Application.Settings;
using SelfClaw.Application.Subagents;
using SelfClaw.Core.Interfaces;
using SelfClaw.Core.Options;
using SelfClaw.Desktop.Services.Activities;
using SelfClaw.Desktop.Services.Agents;
using SelfClaw.Desktop.Services.AiProviders;
using SelfClaw.Desktop.Services.Appearance;
using SelfClaw.Desktop.Services.Attachments;
using SelfClaw.Desktop.Services.Automation;
using SelfClaw.Desktop.Services.Compression;
using SelfClaw.Desktop.Services.ConversationInputs;
using SelfClaw.Desktop.Services.Dialogs;
using SelfClaw.Desktop.Services.Extensions;
using SelfClaw.Desktop.Services.Git;
using SelfClaw.Desktop.Services.ImageGeneration;
using SelfClaw.Desktop.Services.Lifecycle;
using SelfClaw.Desktop.Services.Network;
using SelfClaw.Desktop.Services.Questions;
using SelfClaw.Desktop.Services.SystemTray;
using SelfClaw.Desktop.Services.Terminal;
using SelfClaw.Desktop.Services.Threading;
using SelfClaw.Desktop.Services.Tools;
using SelfClaw.Desktop.Services.Transcript;
using SelfClaw.Desktop.Services.Usage;
using SelfClaw.Desktop.Services.WebView;
using SelfClaw.Desktop.Services.Windowing;
using SelfClaw.Desktop.Services.Workspace;
using SelfClaw.Infrastructure;
using SelfClaw.Infrastructure.Automation;
using SelfClaw.Platform.Windows;
using SelfClaw.Presentation;
using SelfClaw.Presentation.Activities;
using SelfClaw.Presentation.Approvals;
using SelfClaw.Presentation.ConversationInputs;
using SelfClaw.Presentation.Questions;
using SelfClaw.Presentation.Shell;
using SelfClaw.Presentation.Terminal;
using SelfClaw.Presentation.Transcript;

namespace SelfClaw.Desktop.Composition;

internal static class DesktopServiceRegistration
{
    /// <summary>
    /// Unified explicit composition root for the WPF Desktop host: wires Infrastructure (with
    /// fallback policy sources disabled and subagent coordination required), Windows platform
    /// adapters, Application orchestration, Presentation ViewModels, and the WPF/WebView2 shell.
    /// </summary>
    internal static IServiceCollection AddSelfClawDesktopHost(
        this IServiceCollection services,
        StoragePaths storagePaths,
        Dispatcher dispatcher)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(storagePaths);
        ArgumentNullException.ThrowIfNull(dispatcher);

        services.AddSelfClawInfrastructure(options =>
        {
            options.StoragePaths = storagePaths;
            options.RegisterDefaultPolicySources = false;
            options.RequireSubagentCoordination = true;
        });
        services.AddSelfClawWindowsPlatform();
        services.AddSelfClawApplication();
        services.AddSelfClawPresentation();
        services.AddSelfClawDesktop(dispatcher);
        return services;
    }

    internal static void ValidateSelfClawDesktopHost(this IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.ValidateSelfClawInfrastructureComposition();
        services.ValidateSelfClawApplicationComposition();
    }

    internal static void AddSelfClawDesktop(this IServiceCollection services, Dispatcher dispatcher)
    {
        ArgumentNullException.ThrowIfNull(dispatcher);
        services.AddSingleton(dispatcher);
        services.AddSingleton<IUiDispatcher>(new WpfUiDispatcher(dispatcher));
        services.AddSingleton<IUiTimerFactory>(new WpfUiTimerFactory(dispatcher));

        services.AddSingleton<WpfMainWindowShellTarget>();
        services.AddSingleton<IMainWindowVisibilitySource>(serviceProvider =>
            serviceProvider.GetRequiredService<WpfMainWindowShellTarget>());
        services.AddSingleton<IShellActivationTarget>(serviceProvider =>
            serviceProvider.GetRequiredService<WpfMainWindowShellTarget>());
        services.AddSingleton<IShellNavigationTarget, DesktopShellNavigationTarget>();

        services.AddSingleton<WpfShellShutdownHook>();
        services.AddSingleton<IShellShutdownHook>(serviceProvider =>
            serviceProvider.GetRequiredService<WpfShellShutdownHook>());

        services.AddSelfClawAutomationTickerScheduling(
            (provider, taskId, scheduledForUtc, cancellationToken) =>
                provider.GetRequiredService<AutomationSchedulerHost>()
                    .HandleTickerAsync(taskId, scheduledForUtc, cancellationToken));

        services.AddSingleton<IMediaAssetUriResolver, WebViewVirtualHostAssetResolver>();
        services.AddSingleton<WebViewHostChannel>();
        services.AddSingleton<ToolApprovalPresenter>();
        services.AddSingleton<UserQuestionPresenter>();
        services.AddSingleton<ConversationInputPublisher>();
        services.AddSingleton<ConversationInputBridge>();
        services.AddSingleton<TranscriptDelivery>();
        services.AddSingleton(serviceProvider => new ActivityPanelPublisher(
            serviceProvider.GetRequiredService<ActivityPanelViewModel>(),
            serviceProvider.GetRequiredService<WebViewHostChannel>(),
            serviceProvider.GetRequiredService<IUiDispatcher>(),
            serviceProvider.GetRequiredService<ILogger<ActivityPanelPublisher>>()));
        services.AddSingleton(serviceProvider => new TerminalHostController(
            serviceProvider.GetRequiredService<TerminalPaneViewModel>(),
            serviceProvider.GetRequiredService<WebViewHostChannel>()));
        services.AddSingleton<IFileDialogService, WpfFileDialogService>();
        services.AddSingleton<AttachmentBridge>();
        services.AddSingleton<AppearanceSettingsBridge>();
        services.AddSingleton<DirectCompressionSettingsBridge>();
        services.AddSingleton<WorkspaceToolsSettingsBridge>();
        services.AddSingleton<NetworkProxySettingsBridge>();
        services.AddSingleton<AiProviderSettingsBridge>();
        services.AddSingleton<ExtensionSettingsBridge>();
        services.AddSingleton<AgentSettingsBridge>();
        services.AddSingleton<AutomationBridge>();
        services.AddSingleton<UsageStatisticsBridge>();
        services.AddSingleton<SystemTrayService>();
        services.AddSingleton<WorkspaceSelectionBridge>();
        services.AddSingleton<GitWorkspaceBridge>();
        services.AddSingleton<GitDiffBridge>();
        services.AddSingleton<ImageGenerationBridge>();
        services.AddSingleton(serviceProvider => new ActivityPanelBridge(
            serviceProvider.GetRequiredService<ActivityPanelPublisher>(),
            serviceProvider.GetRequiredService<SubagentActivityService>(),
            serviceProvider.GetRequiredService<ISubagentTaskCoordinator>(),
            serviceProvider.GetRequiredService<WebViewHostChannel>(),
            serviceProvider.GetRequiredService<IUiDispatcher>()));
        services.AddSingleton(serviceProvider => new WebViewMessageRouter(
            serviceProvider.GetRequiredService<AiProviderSettingsBridge>(),
            serviceProvider.GetRequiredService<ExtensionSettingsBridge>(),
            serviceProvider.GetRequiredService<AgentSettingsBridge>(),
            serviceProvider.GetRequiredService<AppearanceSettingsBridge>(),
            serviceProvider.GetRequiredService<DirectCompressionSettingsBridge>(),
            serviceProvider.GetRequiredService<WorkspaceToolsSettingsBridge>(),
            serviceProvider.GetRequiredService<NetworkProxySettingsBridge>(),
            serviceProvider.GetRequiredService<WorkspaceSelectionBridge>(),
            serviceProvider.GetRequiredService<TerminalHostController>(),
            serviceProvider.GetRequiredService<ShellViewModel>(),
            serviceProvider.GetRequiredService<ToolApprovalPresenter>(),
            serviceProvider.GetRequiredService<UserQuestionPresenter>(),
            serviceProvider.GetRequiredService<WebViewHostChannel>(),
            serviceProvider.GetRequiredService<TranscriptDelivery>(),
            serviceProvider.GetRequiredService<GitWorkspaceBridge>(),
            serviceProvider.GetRequiredService<GitDiffBridge>(),
            serviceProvider.GetRequiredService<ConversationInputBridge>(),
            serviceProvider.GetRequiredService<ActivityPanelBridge>(),
            serviceProvider.GetRequiredService<AutomationBridge>(),
            serviceProvider.GetRequiredService<AttachmentBridge>(),
            serviceProvider.GetRequiredService<UsageStatisticsBridge>(),
            serviceProvider.GetRequiredService<ImageGenerationBridge>(),
            serviceProvider.GetRequiredService<ILogger<WebViewMessageRouter>>()));
        services.AddSingleton(serviceProvider => new MainWindow(
            serviceProvider.GetRequiredService<ShellViewModel>(),
            serviceProvider.GetRequiredService<WebViewHostChannel>(),
            serviceProvider.GetRequiredService<WebViewMessageRouter>(),
            serviceProvider.GetRequiredService<TerminalHostController>(),
            serviceProvider.GetRequiredService<AppearanceSettingsService>(),
            serviceProvider.GetRequiredService<StoragePaths>(),
            serviceProvider.GetRequiredService<INativeWindowEffects>(),
            serviceProvider.GetRequiredService<INativeWindowActivation>(),
            serviceProvider.GetRequiredService<ILogger<MainWindow>>()));
    }
}
