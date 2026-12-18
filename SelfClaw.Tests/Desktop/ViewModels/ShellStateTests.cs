using SelfClaw.Application.Agents;
using SelfClaw.Application.Agents.Definitions;
using SelfClaw.Application.ConversationInputs;
using SelfClaw.Application.Notifications;
using SelfClaw.Application.Questions;
using SelfClaw.Application.Approvals;
using SelfClaw.Desktop.Services.ConversationInputs;
using SelfClaw.Desktop.Services.Questions;
using SelfClaw.Desktop.Services.Tools;
using SelfClaw.Desktop.Services.Windowing;
using System.Windows.Threading;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using SelfClaw.Core.Interfaces;
using SelfClaw.Core.Models;
using SelfClaw.Core.Runtime;
using SelfClaw.Application.AgentActivity;
using SelfClaw.Application.Workspace;
using SelfClaw.Application.Runtime;
using SelfClaw.Desktop.Services.Threading;
using SelfClaw.Desktop.Services.Transcript;
using SelfClaw.Desktop.Services.WebView;
using SelfClaw.Infrastructure.Data.Sqlite;
using SelfClaw.Infrastructure.Data.Sqlite.Repositories;
using SelfClaw.Core.Options;
using SelfClaw.Presentation.Shell;
using SelfClaw.Presentation.Transcript;
using SelfClaw.Presentation.Workspace;
using SelfClaw.Tests.TestDoubles;

namespace SelfClaw.Tests.Desktop.ViewModels;

public sealed class ShellStateTests
{
    [Fact]
    public Task Choosing_another_workspace_deselects_the_old_conversation_without_clearing_the_new_workspace()
        => WpfDispatcherTest.RunAsync(async () =>
        {
            using var context = new ShellContext();
            var first = await context.AddRootAsync("first");
            var second = await context.AddRootAsync("second");
            var conversation = await context.AddConversationAsync("build", first.Id);
            await context.Shell.InitializeAsync();
            await context.Shell.Navigation.SelectConversationAsync(conversation.Id);
            context.Shell.Workspaces.SelectWorkspaceRoot(second.Id);
            context.Shell.Workspaces.SelectedWorkspaceRoot?.Id.Should().Be(second.Id);
            context.Shell.Navigation.SelectedConversation.Should().BeNull();
        });

    [Fact]
    public Task New_chat_keeps_the_selected_workspace_only_for_the_sidebar_top_button()
        => WpfDispatcherTest.RunAsync(async () =>
        {
            using var context = new ShellContext();
            var workspace = await context.AddRootAsync("first");
            var conversation = await context.AddConversationAsync("build", workspace.Id);
            await context.Shell.InitializeAsync();
            await context.Shell.Navigation.SelectConversationAsync(conversation.Id);
            context.Shell.Workspaces.SelectedWorkspaceRoot?.Id.Should().Be(workspace.Id);

            await context.Shell.Navigation.StartNewConversationAsync(keepWorkspace: true);
            context.Shell.Navigation.SelectedConversation.Should().BeNull();
            context.Shell.Workspaces.SelectedWorkspaceRoot?.Id.Should().Be(workspace.Id);

            await context.Shell.Navigation.StartNewConversationAsync();
            context.Shell.Workspaces.SelectedWorkspaceRoot.Should().BeNull();
        });

    [Fact]
    public Task Agent_refresh_preserves_display_context_and_runtime_and_deleted_definitions_fail_explicitly()
        => WpfDispatcherTest.RunAsync(async () =>
        {
            using var context = new ShellContext();
            context.Agents.CreateAgent(new("agent-a", "Agent A", "", AgentExecutionMode.Direct, "A instructions"));
            var conversation = await context.AddConversationAsync("agent-a");
            await context.Shell.InitializeAsync();
            await context.Shell.Navigation.SelectConversationAsync(conversation.Id);
            context.Agents.CreateAgent(new("agent-b", "Agent B", "", AgentExecutionMode.Direct, "B instructions"));
            context.Shell.Composer.SelectedAgentId.Should().Be("agent-a");
            (await context.Shell.Composer.SubmitPromptAsync("use A")).Accepted.Should().BeTrue();
            context.Inputs.Submissions.Should().ContainSingle().Which.Agent.Id.Should().Be("agent-a");
            await context.StopTurnsAsync();
            context.Agents.DeleteAgent("agent-a");
            context.Shell.Composer.SelectedAgentId.Should().Be("agent-a");
            var rejected = await context.Shell.Composer.SubmitPromptAsync("missing definition");
            rejected.Accepted.Should().BeFalse();
            rejected.Error.Should().Contain("agent-a");
        });

    [Fact]
    public Task Notification_arguments_activate_the_owned_interactive_conversation_and_report_deleted_targets()
        => WpfDispatcherTest.RunAsync(async () =>
        {
            using var context = new ShellContext();
            var conversation = await context.AddConversationAsync("build");
            var shellTarget = new NoOpShellActivationTarget();
            var navigationTarget = new DesktopShellNavigationTarget(context.Shell, new WebViewHostChannel());
            var notifications = new NotificationActivationCoordinator(
                context.Conversations,
                new ToolApprovalCoordinator(),
                shellTarget,
                navigationTarget,
                new WpfUiDispatcher(Dispatcher.CurrentDispatcher),
                NullLogger<NotificationActivationCoordinator>.Instance);
            var payload = new HostNotificationActivation(
                HostNotificationActionKind.OpenConversation,
                ConversationId: conversation.Id);
            (await notifications.HandleActivationAsync(payload)).Should().BeTrue();
            shellTarget.RestoreCalls.Should().Be(1);
            context.Shell.Navigation.SelectedConversation?.Id.Should().Be(conversation.Id);
            await context.Conversations.DeleteConversationAsync(conversation.Id);
            (await notifications.HandleActivationAsync(payload)).Should().BeFalse();
        });

    [Fact]
    public Task Initialization_is_shared_and_workspace_add_failure_can_be_retried() => WpfDispatcherTest.RunAsync(async () =>
    {
        using var context = new ShellContext();
        await context.AddRootAsync("first");
        var first = context.Shell.InitializeAsync();
        var second = context.Shell.InitializeAsync();
        second.Should().BeSameAs(first);
        await first;
        context.Shell.Workspaces.WorkspaceRoots.Should().ContainSingle();

        // 不存在的路径由仓储层在写入前拒绝，所以下面这次重试从同样的状态出发。
        var added = Path.Combine(context.RootPath, "added");
        await FluentActions.Awaiting(() => context.Shell.Workspaces.SelectOrAddWorkspaceRootAsync(added))
            .Should().ThrowAsync<DirectoryNotFoundException>();
        context.Shell.Workspaces.WorkspaceRoots.Should().ContainSingle();

        Directory.CreateDirectory(added);
        await context.Shell.Workspaces.SelectOrAddWorkspaceRootAsync(added);
        context.Shell.Workspaces.WorkspaceRoots.Should().HaveCount(2);

        // 添加一个工作目录不应该重新探测所有已登记根目录的 git 状态：每次探测都是若干个 git.exe
        // 进程，正是它让这个动作要花好几秒。新根自己的状态由工作区桥在回包时按需探测。
        context.Query.Calls.Should().Be(0);
    });

    [Fact]
    public Task Delayed_workspace_refresh_preserves_new_selection_and_notifies_only_on_dispatcher()
        => WpfDispatcherTest.RunAsync(async () =>
        {
            using var context = new ShellContext();
            var first = await context.AddRootAsync("first");
            var second = await context.AddRootAsync("second");
            await context.Shell.InitializeAsync();
            context.Shell.Workspaces.SelectWorkspaceRoot(first.Id);
            var notifications = 0;
            var dispatcher = Dispatcher.CurrentDispatcher;
            context.Shell.Workspaces.PropertyChanged += (_, _) => { dispatcher.VerifyAccess(); notifications++; };
            context.Query.PauseNext();
            var refresh = context.Shell.Workspaces.ReloadWorkspaceSelectionAsync();
            await context.Query.Entered.Task;
            context.Shell.Workspaces.SelectWorkspaceRoot(second.Id);
            await Task.Run(() => context.Query.Release.TrySetResult());
            await refresh;
            context.Shell.Workspaces.SelectedWorkspaceRoot?.Id.Should().Be(second.Id);
            notifications.Should().BeGreaterThan(0);
        });

    [Fact]
    public Task Direct_submission_keeps_its_submit_time_target_after_navigation()
        => WpfDispatcherTest.RunAsync(async () =>
        {
            using var context = new ShellContext();
            var first = await context.AddConversationAsync("build");
            var second = await context.AddConversationAsync("build");
            await context.Shell.InitializeAsync();
            await context.Shell.Navigation.SelectConversationAsync(first.Id);

            (await context.Shell.Composer.SubmitPromptAsync("for the first")).Accepted.Should().BeTrue();

            // Navigation after the ACK must not move the already-accepted input to the new selection.
            await context.Shell.Navigation.SelectConversationAsync(second.Id);
            context.Inputs.Submissions.Should().ContainSingle().Which.ConversationId.Should().Be(first.Id);
        });

    [Fact]
    public Task Window_title_follows_the_selected_conversation_and_falls_back_to_the_app_name()
        => WpfDispatcherTest.RunAsync(async () =>
        {
            using var context = new ShellContext();
            var conversation = await context.AddConversationAsync("build");
            await context.Shell.InitializeAsync();

            // 没有选中会话时任务栏需要一个恒定名字：空标题会被系统显示成 exe 文件名。
            context.Shell.WindowTitle.Should().Be("SelfClaw");

            await context.Shell.Navigation.SelectConversationAsync(conversation.Id);
            context.Shell.WindowTitle.Should().Be("Target conversation - SelfClaw");

            // 重命名是任务栏最容易落后的一步：标题只改库里的 title，会话 id 不变。
            await context.Shell.Navigation.RenameConversationAsync(conversation.Id, "Renamed for the taskbar");
            context.Shell.WindowTitle.Should().Be("Renamed for the taskbar - SelfClaw");

            // 新对话回到应用名，不能残留上一条会话的标题。
            await context.Shell.Navigation.StartNewConversationAsync(keepWorkspace: true);
            context.Shell.WindowTitle.Should().Be("SelfClaw");
        });

    private sealed class ShellContext : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "SelfClawTests", Guid.NewGuid().ToString("N"));
        private readonly SqliteWorkspaceRepository _roots;
        private readonly AgentActivityCoordinator _activity;
        private readonly TranscriptDelivery _delivery;
        private readonly ConversationSessionCoordinator _sessions;
        private readonly ConversationRunCoordinator _runs;

        public ShellContext()
        {
            var paths = StoragePathDefaults.Create(_root, Path.Combine(_root, "test.db"), Path.Combine(_root, "secrets"));
            var database = new SqliteDatabase(paths);
            var conversations = new SqliteConversationRepository(database);
            Conversations = conversations;
            _roots = new SqliteWorkspaceRepository(database);
            var approval = new ToolApprovalCoordinator();
            var questions = new UserQuestionCoordinator();
            _activity = new AgentActivityCoordinator(approval, questions, NullLogger<AgentActivityCoordinator>.Instance);
            var uiDispatcher = new WpfUiDispatcher(Dispatcher.CurrentDispatcher);
            var timerFactory = new WpfUiTimerFactory(Dispatcher.CurrentDispatcher);
            var transcriptSignal = new TranscriptChangeSignal();
            var selectionState = new ShellSelectionState();
            var projection = new TranscriptProjection(paths, new WebViewVirtualHostAssetResolver());
            var turns = new SqliteConversationTurnRepository(database);
            var inputs = new SqliteConversationInputRepository(database);
            _runs = new ConversationRunCoordinator(inputs, inputs, new ConversationInputChangeNotifier(), NullLogger<ConversationRunCoordinator>.Instance);
            _sessions = new ConversationSessionCoordinator(conversations, turns, new EmptyConversationCompactionRepository(), _runs, transcriptSignal);
            var titleService = new ConversationTitleService(new SelfClaw.Tests.TestDoubles.NoOpConversationTitleGenerator(),
                conversations, NullLogger<ConversationTitleService>.Instance);
            var workspaces = new ConversationWorkspaceService(_roots, query: Query);
            var changes = new SelfClaw.Infrastructure.Extensions.ExtensionStateChangeNotifier();
            Agents = new AgentSettingsService(new DesktopAgentDefinitionService(paths),
                    new SelfClaw.Application.Agents.Definitions.SubagentDefinitionCatalog(paths),
                    new EmptyExtensionSettingsService(), changes);
            Inputs = new SelfClaw.Tests.TestDoubles.FakeConversationInputCoordinator();
            var workspaceSelector = new WorkspaceSelectorViewModel(workspaces, selectionState, dispatcher: uiDispatcher);
            var composer = new ComposerViewModel(Agents, _runs, Inputs, workspaces, conversations, workspaceSelector,
                selectionState, NullLogger<ComposerViewModel>.Instance, uiDispatcher);
            var navigation = new ConversationNavigationViewModel(conversations, _sessions, _activity,
                new ConversationDeletionService(_runs, _sessions, new NoOpSubagentConversationLifecycle(), workspaces, conversations),
                titleService, workspaceSelector, composer, selectionState, NullLogger<ConversationNavigationViewModel>.Instance, uiDispatcher);
            var chatSession = new ChatSessionViewModel(transcriptSignal, selectionState, _sessions, _runs, Inputs,
                projection, workspaceSelector, composer, navigation, uiDispatcher, timerFactory, NullLogger<ChatSessionViewModel>.Instance);
            _delivery = new TranscriptDelivery(new WebViewHostChannel(), timerFactory, chatSession);
            Shell = new ShellViewModel(workspaceSelector, navigation, chatSession, composer, selectionState, changes, uiDispatcher);
        }

        public DelayedQuery Query { get; } = new();
        public SelfClaw.Tests.TestDoubles.FakeConversationInputCoordinator Inputs { get; }
        public string RootPath => _root;
        public ShellViewModel Shell { get; }
        public AgentSettingsService Agents { get; }
        public SqliteConversationRepository Conversations { get; }
        public Task StopTurnsAsync() => _runs.StopAsync(CancellationToken.None);
        public Task<ConversationRecord> AddConversationAsync(string agentId, Guid? workspaceRootId = null)
        {
            var now = DateTimeOffset.UtcNow;
            return Conversations.UpsertConversationAsync(new ConversationRecord(Guid.NewGuid(), "Target conversation", workspaceRootId,
                ToolPermissionMode.RequireApproval, agentId, now, now));
        }

        public Task<WorkspaceRoot> AddRootAsync(string name)
        {
            var now = DateTimeOffset.UtcNow;
            return _roots.UpsertWorkspaceRootAsync(new WorkspaceRoot(Guid.NewGuid(), name, Path.Combine(_root, name), now, now));
        }

        public void Dispose()
        {
            Shell.Dispose();
            _sessions.Dispose();
            _runs.Dispose();
            _delivery.Dispose();
            _activity.Dispose();
            using var connection = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
            { DataSource = Path.Combine(_root, "test.db"), Mode = Microsoft.Data.Sqlite.SqliteOpenMode.ReadWrite, ForeignKeys = true, Pooling = true }.ToString());
            Microsoft.Data.Sqlite.SqliteConnection.ClearPool(connection);
            if (Directory.Exists(_root)) Directory.Delete(_root, true);
        }
    }

    private sealed class DelayedQuery : IGitWorkspaceQuery
    {
        private bool _pause;
        private int _calls;
        public TaskCompletionSource Entered { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Calls => Volatile.Read(ref _calls);
        public void PauseNext() { _pause = true; Entered = new(TaskCreationOptions.RunContinuationsAsynchronously); Release = new(TaskCreationOptions.RunContinuationsAsynchronously); }
        public async Task<GitWorkspaceState> GetStateAsync(WorkspaceRoot root, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _calls);
            if (_pause)
            {
                _pause = false;
                Entered.TrySetResult();
                await Release.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            return new(false, false, null, null, null, null, null, null, false, false, null, null, false, null, null, false, [], []);
        }
    }
}
