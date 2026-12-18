using SelfClaw.Application.Agents;
using SelfClaw.Application.ConversationInputs;
using SelfClaw.Application.Questions;
using SelfClaw.Application.Approvals;
using SelfClaw.Tests.TestDoubles;
using SelfClaw.Desktop.Services.Agents;
using SelfClaw.Application.Agents.Definitions;
using SelfClaw.Desktop.Services.Tools;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using SelfClaw.Core.Interfaces;
using SelfClaw.Core.Models;
using SelfClaw.Application.AgentActivity;
using SelfClaw.Desktop.Services.ConversationInputs;
using SelfClaw.Desktop.Services.Questions;
using SelfClaw.Application.Workspace;
using SelfClaw.Application.Runtime;
using SelfClaw.Desktop.Services.Transcript;
using SelfClaw.Desktop.Services.WebView;
using SelfClaw.Core.Options;
using SelfClaw.Presentation.Shell;
using SelfClaw.Presentation.Transcript;
using SelfClaw.Presentation.Workspace;

namespace SelfClaw.Tests.Desktop.ViewModels;

public sealed class MainWindowViewModelSubmissionTests
{
    [Fact]
    public async Task SubmitPromptAsync_accepts_direct_through_the_input_coordinator_without_executing_a_turn()
    {
        using var harness = await Harness.CreateAsync(CreateConversation(Guid.NewGuid(), DateTimeOffset.UtcNow));

        var result = await harness.Shell.Composer.SubmitPromptAsync("first prompt");

        result.Accepted.Should().BeTrue();
        harness.Inputs.Submissions.Should().ContainSingle().Which.Prompt.Should().Be("first prompt");
        harness.Inputs.Submissions[0].ConversationId.Should().Be(harness.Conversation.Id);
    }

    // 再发一条消息就是「最后一次对话时间」前进：不刷新它，刚发过消息的会话会继续赖在侧栏归档里，
    // 而列表重载只发生在初始化 / 删除 / 重命名之后。
    [Fact]
    public async Task SubmitPromptAsync_refreshes_the_navigation_timestamp_of_an_existing_conversation()
    {
        var stale = DateTimeOffset.UtcNow.AddDays(-30);
        using var harness = await Harness.CreateAsync(CreateConversation(Guid.NewGuid(), stale));

        (await harness.Shell.Composer.SubmitPromptAsync("follow up")).Accepted.Should().BeTrue();

        var published = harness.LastNavigationTimestamp();
        published.Should().BeAfter(DateTimeOffset.UtcNow.AddMinutes(-5));
    }

    // 自动总结标题在回合中途写库并重载列表，而 composer 的会话快照仍是首条消息的截断标题：
    // 回合没结束时再发一条（steer）如果拿这份快照回填，侧栏就会退回「用户的第一句话」。
    [Fact]
    public async Task SubmitPromptAsync_keeps_a_title_that_changed_outside_the_composer_snapshot()
    {
        using var harness = await Harness.CreateAsync(CreateConversation(Guid.NewGuid(), DateTimeOffset.UtcNow));
        await harness.Shell.Navigation.RenameConversationAsync(harness.Conversation.Id, "Summarized title");

        (await harness.Shell.Composer.SubmitPromptAsync("steer the running turn")).Accepted.Should().BeTrue();

        harness.LastNavigationTitle().Should().Be("Summarized title",
            "a second message must not resurrect the staleness of the composer's conversation snapshot");
        harness.Shell.Navigation.SelectedConversation!.Title.Should().Be("Summarized title",
            "the selected conversation must follow the reloaded record, not the snapshot it was selected with");
    }

    private static ConversationRecord CreateConversation(Guid id, DateTimeOffset updatedAtUtc)
        => new(
            id,
            "Conversation",
            null,
            ToolPermissionMode.RequireApproval,
            "build",
            updatedAtUtc,
            updatedAtUtc);

    private sealed class ControlledConversationRepository : IConversationRepository, IWorkspaceRootRepository
    {
        private ConversationRecord _conversation;
        private readonly TaskCompletionSource<IReadOnlyList<MessageRecord>> _messagesSource =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource<IReadOnlyList<ToolExecutionRecord>> _toolRunsSource =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public ControlledConversationRepository(ConversationRecord conversation)
        {
            _conversation = conversation;
        }

        public void CompleteMessages(Guid conversationId, IReadOnlyList<MessageRecord> messages)
            => _messagesSource.TrySetResult(messages);

        public void CompleteToolRuns(Guid conversationId, IReadOnlyList<ToolExecutionRecord> toolRuns)
            => _toolRunsSource.TrySetResult(toolRuns);

        public Task InitializeAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<IReadOnlyList<ConversationRecord>> ListConversationsAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<ConversationRecord>>([_conversation]);

        public Task<ConversationRecord?> GetConversationAsync(Guid conversationId, CancellationToken cancellationToken = default)
            => Task.FromResult<ConversationRecord?>(_conversation.Id == conversationId ? _conversation : null);

        public Task<ConversationRecord> UpsertConversationAsync(ConversationRecord conversation, CancellationToken cancellationToken = default)
        {
            if (conversation.Id == _conversation.Id) _conversation = conversation;
            return Task.FromResult(conversation);
        }

        public Task DeleteConversationAsync(Guid conversationId, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task<IReadOnlyList<MessageRecord>> ListMessagesAsync(Guid conversationId, CancellationToken cancellationToken = default)
            => _messagesSource.Task.WaitAsync(cancellationToken);

        public Task<IReadOnlyList<ToolExecutionRecord>> ListToolExecutionsAsync(Guid conversationId, CancellationToken cancellationToken = default)
            => _toolRunsSource.Task.WaitAsync(cancellationToken);

        public Task<IReadOnlyList<WorkspaceRoot>> ListWorkspaceRootsAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<WorkspaceRoot>>([]);

        public Task<WorkspaceRoot> UpsertWorkspaceRootAsync(WorkspaceRoot workspaceRoot, CancellationToken cancellationToken = default)
            => Task.FromResult(workspaceRoot);

        public Task DeleteWorkspaceRootAsync(Guid workspaceRootId, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }

    // 整条 ViewModel 链路的装配只写一次：宿主消息列表就是 shell 发出去的 JSON，
    // 断言导航数据不必为了拿到它另开一条内存通道。
    private sealed class Harness : IDisposable
    {
        private readonly string _storageRoot;
        private readonly AgentActivityCoordinator _activityCoordinator;
        private readonly ConversationRunCoordinator _runs;
        private readonly TranscriptDelivery _delivery;

        private Harness(ConversationRecord conversation, string storageRoot, AgentActivityCoordinator activityCoordinator,
            ConversationRunCoordinator runs, TranscriptDelivery delivery,
            FakeConversationInputCoordinator inputs, ShellViewModel shell, List<string> hostMessages)
        {
            Conversation = conversation;
            _storageRoot = storageRoot;
            _activityCoordinator = activityCoordinator;
            _runs = runs;
            _delivery = delivery;
            Inputs = inputs;
            Shell = shell;
            HostMessages = hostMessages;
        }

        public ConversationRecord Conversation { get; }
        public FakeConversationInputCoordinator Inputs { get; }
        public ShellViewModel Shell { get; }
        public List<string> HostMessages { get; }

        public static async Task<Harness> CreateAsync(ConversationRecord conversation)
        {
            var repository = new ControlledConversationRepository(conversation);
            var inputs = new FakeConversationInputCoordinator();
            var storageRoot = Path.Combine(Path.GetTempPath(), "SelfClawTests", Guid.NewGuid().ToString("N"));
            var storagePaths = StoragePathDefaults.Create(
                storageRoot,
                Path.Combine(storageRoot, "selfclaw.db"),
                Path.Combine(storageRoot, "secrets"));
            var toolApprovalHandler = new ToolApprovalCoordinator();
            var userQuestionHandler = new UserQuestionCoordinator();
            var activityCoordinator = new AgentActivityCoordinator(
                toolApprovalHandler,
                userQuestionHandler,
                NullLogger<AgentActivityCoordinator>.Instance);
            var turns = new RecordingConversationTurnRepository(repository);
            var inputStore = new EmptyConversationInputRepository();
            var runs = new ConversationRunCoordinator(inputStore, new EmptyConversationInputSteeringStore(), new ConversationInputChangeNotifier(), NullLogger<ConversationRunCoordinator>.Instance);
            var projection = new TranscriptProjection(storagePaths, new WebViewVirtualHostAssetResolver());
            var hostMessages = new List<string>();
            var channel = new WebViewHostChannel();
            TranscriptDelivery? delivery = null;
            // 宿主不 ack 就只有第一条 payload 能出去：把每条待发快照都确认掉，才能读到最新一次发布。
            channel.Attach(json =>
            {
                hostMessages.Add(json);
                delivery?.Acknowledge(ReadRevision(json));
            });
            var uiDispatcher = new ImmediateUiDispatcher();
            var timerFactory = new ManualUiTimerFactory();
            var transcriptSignal = new TranscriptChangeSignal();
            var selectionState = new ShellSelectionState();
            var sessions = new ConversationSessionCoordinator(repository, turns, new EmptyConversationCompactionRepository(), runs, transcriptSignal);
            var titleService = new ConversationTitleService(
                new SelfClaw.Tests.TestDoubles.NoOpConversationTitleGenerator(),
                repository,
                NullLogger<ConversationTitleService>.Instance);
            var workspaces = new ConversationWorkspaceService(repository);
            var changes = new SelfClaw.Infrastructure.Extensions.ExtensionStateChangeNotifier();
            var agentSettings = new AgentSettingsService(new DesktopAgentDefinitionService(storagePaths),
                new SubagentDefinitionCatalog(storagePaths),
                new EmptyExtensionSettingsService(), changes);
            var workspaceSelector = new WorkspaceSelectorViewModel(workspaces, selectionState, dispatcher: uiDispatcher);
            var composer = new ComposerViewModel(agentSettings, runs, inputs, workspaces, repository, workspaceSelector,
                selectionState, NullLogger<ComposerViewModel>.Instance, uiDispatcher);
            var navigation = new ConversationNavigationViewModel(repository, sessions, activityCoordinator,
                new ConversationDeletionService(runs, sessions, new NoOpSubagentConversationLifecycle(), workspaces, repository),
                titleService, workspaceSelector, composer, selectionState, NullLogger<ConversationNavigationViewModel>.Instance, uiDispatcher);
            var chatSession = new ChatSessionViewModel(transcriptSignal, selectionState, sessions, runs, inputs,
                projection, workspaceSelector, composer, navigation, uiDispatcher, timerFactory, NullLogger<ChatSessionViewModel>.Instance);
            delivery = new TranscriptDelivery(channel, timerFactory, chatSession);
            channel.MarkReady();
            var shell = new ShellViewModel(workspaceSelector, navigation, chatSession, composer, selectionState, changes, uiDispatcher);

            var harness = new Harness(conversation, storageRoot, activityCoordinator, runs, delivery,
                inputs, shell, hostMessages);
            try
            {
                await shell.InitializeAsync();
                repository.CompleteMessages(conversation.Id, []);
                repository.CompleteToolRuns(conversation.Id, []);
                await shell.Navigation.SelectConversationAsync(conversation.Id);
                return harness;
            }
            catch
            {
                harness.Dispose();
                throw;
            }
        }

        private static long ReadRevision(string payload)
        {
            using var document = JsonDocument.Parse(payload);
            return document.RootElement.GetProperty("revision").GetInt64();
        }

        public DateTimeOffset LastNavigationTimestamp()
            => DateTimeOffset.Parse(LastNavigationItem().GetProperty("updatedAtUtc").GetString()!);

        public string LastNavigationTitle() => LastNavigationItem().GetProperty("title").GetString()!;

        private JsonElement LastNavigationItem()
        {
            // 补丁只有导航真的变了才带 conversations：倒着找最近一条真正装着导航数据的上报。
            for (var index = HostMessages.Count - 1; index >= 0; index--)
            {
                using var payload = JsonDocument.Parse(HostMessages[index]);
                if (!payload.RootElement.TryGetProperty("conversations", out var conversations)) continue;
                foreach (var conversation in conversations.EnumerateArray())
                {
                    if (conversation.GetProperty("id").GetString() == Conversation.Id.ToString("D")) return conversation.Clone();
                }
            }

            throw new InvalidOperationException("No published transcript payload carried navigation data.");
        }

        public void Dispose()
        {
            Shell.Dispose();
            _delivery.Dispose();
            _runs.Dispose();
            _activityCoordinator.Dispose();
            if (Directory.Exists(_storageRoot))
            {
                Directory.Delete(_storageRoot, recursive: true);
            }
        }
    }
}
