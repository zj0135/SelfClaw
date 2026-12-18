using System.Runtime.Versioning;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using SelfClaw.Application;
using SelfClaw.Core.Interfaces;
using SelfClaw.Core.Options;
using SelfClaw.Core.Storage;
using SelfClaw.Infrastructure;
using SelfClaw.Platform.Windows;
using SelfClaw.Presentation;
using SelfClaw.Presentation.Activities;
using SelfClaw.Presentation.Approvals;
using SelfClaw.Presentation.ConversationInputs;
using SelfClaw.Presentation.Questions;
using SelfClaw.Presentation.Shell;
using SelfClaw.Presentation.Terminal;
using SelfClaw.Presentation.Transcript;
using SelfClaw.Presentation.Workspace;
using SelfClaw.Tests.TestDoubles;

namespace SelfClaw.Tests.Presentation;

public sealed class PresentationServiceCollectionExtensionsTests
{
    [Fact]
    public void Presentation_assembly_targets_net10_and_forbids_infrastructure_platform_desktop_and_ui_frameworks()
    {
        var assembly = typeof(PresentationServiceCollectionExtensions).Assembly;
        var targetFramework = assembly
            .GetCustomAttributes(typeof(TargetFrameworkAttribute), inherit: false)
            .Cast<TargetFrameworkAttribute>()
            .Single()
            .FrameworkName;
        targetFramework.Should().Be(".NETCoreApp,Version=v10.0");

        var referenced = assembly
            .GetReferencedAssemblies()
            .Select(name => name.Name)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .ToArray();

        referenced.Should().Contain("SelfClaw.Core");
        referenced.Should().Contain("SelfClaw.Application");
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

    [Fact]
    public async Task AddSelfClawPresentation_resolves_projections_and_factory_creates_isolated_instances()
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
            services.AddSelfClawPresentation();
            services.AddSingleton<IMediaAssetUriResolver>(new LocalFileAssetUriResolver(paths));
            services.AddSingleton<IUiDispatcher, ImmediateUiDispatcher>();
            services.AddSingleton<IUiTimerFactory, ManualUiTimerFactory>();
            services.AddSingleton<IFileDialogService, FakeFileDialogService>();
            services.AddSingleton<IShellActivationTarget, NoOpShellActivationTarget>();
            services.AddSingleton<IShellNavigationTarget, NoOpShellNavigationTarget>();
            services.AddSingleton<IAutomationScheduleRegistrar, NoOpAutomationScheduleRegistrar>();

            await using var provider = services.BuildServiceProvider();
            provider.ValidateSelfClawInfrastructureComposition();
            provider.ValidateSelfClawApplicationComposition();

            var projection = provider.GetRequiredService<TranscriptProjection>();
            var factory = provider.GetRequiredService<ITranscriptProjectionFactory>();
            var first = factory.Create();
            var second = factory.Create();

            first.Should().NotBeSameAs(projection);
            second.Should().NotBeSameAs(first);
            provider.GetRequiredService<ActivityPanelProjection>().Should().NotBeNull();
            provider.GetRequiredService<ActivityPanelSnapshotBuilder>().Should().NotBeNull();

            var shell = provider.GetRequiredService<ShellViewModel>();
            shell.Workspaces.Should().BeSameAs(provider.GetRequiredService<WorkspaceSelectorViewModel>());
            shell.Navigation.Should().BeSameAs(provider.GetRequiredService<ConversationNavigationViewModel>());
            shell.ChatSession.Should().BeSameAs(provider.GetRequiredService<ChatSessionViewModel>());
            shell.Composer.Should().BeSameAs(provider.GetRequiredService<ComposerViewModel>());
            provider.GetRequiredService<IWorkspaceSelectionController>().Should().BeSameAs(shell.Workspaces);
            provider.GetRequiredService<IActivityPanelScopeSource>().Should().BeSameAs(shell.Navigation);
            provider.GetRequiredService<ITranscriptChangeSink>().Should().NotBeNull();
            provider.GetRequiredService<ToolApprovalViewModel>().Should().NotBeNull();
            provider.GetRequiredService<UserQuestionViewModel>().Should().NotBeNull();
            provider.GetRequiredService<ConversationQueueViewModel>().Should().NotBeNull();
            provider.GetRequiredService<ActivityPanelViewModel>().Should().NotBeNull();
            provider.GetRequiredService<TerminalPaneViewModel>().Should().NotBeNull();
        }
        finally
        {
            SqliteTestPools.ClearFor(paths.DatabasePath);
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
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
