using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using SelfClaw.Application.AgentActivity;
using SelfClaw.Application.Approvals;
using SelfClaw.Application.Questions;
using SelfClaw.Application.Terminal;
using SelfClaw.Application.Workspace;
using SelfClaw.Core.Interfaces;
using SelfClaw.Core.Models;
using SelfClaw.Core.Options;
using SelfClaw.Core.Runtime;
using SelfClaw.Infrastructure.Data.Sqlite;
using SelfClaw.Infrastructure.Data.Sqlite.Repositories;
using SelfClaw.Presentation.Approvals;
using SelfClaw.Presentation.Questions;
using SelfClaw.Presentation.Terminal;
using SelfClaw.Presentation.Workspace;
using SelfClaw.Tests.TestDoubles;

namespace SelfClaw.Tests.Presentation;

public sealed class PresentationViewModelTests
{
    [Fact]
    public async Task ToolApprovalViewModel_projects_pending_approval_notifies_host_and_resolves_decisions()
    {
        var approvals = new ToolApprovalCoordinator();
        var questions = new UserQuestionCoordinator();
        using var activity = new AgentActivityCoordinator(approvals, questions, NullLogger<AgentActivityCoordinator>.Instance);
        var notifications = new RecordingHostNotificationService();
        using var viewModel = new ToolApprovalViewModel(approvals, activity, new ImmediateUiDispatcher(), notifications);

        ToolApprovalState? lastState = null;
        viewModel.StateChanged += state => lastState = state;

        var executionId = Guid.NewGuid();
        var conversationId = Guid.NewGuid();
        var pendingTask = approvals.RequestApprovalAsync(new ToolApprovalRequest(
            executionId,
            "write_file",
            "Write file",
            "Writes content",
            new string('a', 2100),
            conversationId));

        viewModel.HasPendingApproval.Should().BeTrue();
        viewModel.CurrentApproval.Should().NotBeNull();
        viewModel.CurrentApproval!.ToolExecutionId.Should().Be(executionId);
        lastState.Should().NotBeNull();
        lastState!.Approval!.ToolExecutionId.Should().Be(executionId);
        notifications.Approvals.Should().ContainSingle();
        notifications.Approvals[0].Message.Should().EndWith("…");

        viewModel.ApproveCurrent().Should().BeTrue();
        (await pendingTask).Should().Be(ToolApprovalDecision.Approved);
        viewModel.HasPendingApproval.Should().BeFalse();
        viewModel.CurrentApproval.Should().BeNull();
    }

    [Fact]
    public async Task UserQuestionViewModel_projects_pending_question_and_skip_current_settles_as_skipped()
    {
        var approvals = new ToolApprovalCoordinator();
        var questions = new UserQuestionCoordinator();
        using var activity = new AgentActivityCoordinator(approvals, questions, NullLogger<AgentActivityCoordinator>.Instance);
        using var viewModel = new UserQuestionViewModel(questions, activity, new ImmediateUiDispatcher());

        UserQuestionState? lastState = null;
        viewModel.StateChanged += state => lastState = state;

        var request = new UserQuestionRequest(
            Guid.NewGuid(),
            [
                new UserQuestionPrompt(
                    Guid.NewGuid(),
                    "Choose runtime?",
                    "Runtime",
                    [new UserQuestionOption("A", "Option A")],
                    MultiSelect: false)
            ],
            Guid.NewGuid(),
            Guid.NewGuid());
        var pendingTask = questions.RequestAnswerAsync(request);

        viewModel.HasPendingQuestion.Should().BeTrue();
        viewModel.CurrentQuestion.Should().NotBeNull();
        viewModel.CurrentQuestion!.RequestId.Should().Be(request.RequestId);
        lastState.Should().NotBeNull();
        lastState!.Question!.RequestId.Should().Be(request.RequestId);

        viewModel.SkipCurrent().Should().BeTrue();
        var answer = await pendingTask;
        answer.Skipped.Should().BeTrue();
        viewModel.HasPendingQuestion.Should().BeFalse();
        viewModel.CurrentQuestion.Should().BeNull();
    }

    [Fact]
    public async Task TerminalPaneViewModel_exposes_state_and_output_stream_without_webview()
    {
        var factory = new StubTerminalSessionFactory();
        var dispatcher = new ImmediateUiDispatcher();
        var timerFactory = new ManualUiTimerFactory();
        var controller = new TerminalSessionController(factory, dispatcher, timerFactory);
        await using var _ = controller;
        await using var viewModel = new TerminalPaneViewModel(controller, dispatcher);

        var states = new List<TerminalSessionState>();
        var outputs = new List<string>();
        var focusCount = 0;
        var clearCount = 0;
        viewModel.StateChanged += states.Add;
        viewModel.OutputReceived += outputs.Add;
        viewModel.FocusRequested += () => focusCount++;
        viewModel.ClearRequested += () => clearCount++;

        await viewModel.MarkViewReadyAsync(100, 30);
        await viewModel.ToggleOpenAsync(Path.GetTempPath());

        viewModel.IsOpen.Should().BeTrue();
        viewModel.IsRunning.Should().BeTrue();
        states.Should().Contain(state => state.IsOpen && state.IsRunning);
        focusCount.Should().BeGreaterThan(0);

        factory.Session!.EmitOutput("hello-presentation");
        timerFactory.Timers.Single().FireTick().Should().BeTrue();
        outputs.Should().ContainSingle().Which.Should().Be("hello-presentation");

        await viewModel.RestartAsync();
        clearCount.Should().Be(1);

        viewModel.Dispose();
        controller.IsRunning.Should().BeTrue("disposing the pane ViewModel only unsubscribes events and must not dispose the shared controller");
    }

    [Fact]
    public async Task WorkspaceSelectorViewModel_browse_picks_and_adds_workspace_folder()
    {
        var root = Path.Combine(Path.GetTempPath(), "SelfClawTests", Guid.NewGuid().ToString("N"));
        var folder = Path.Combine(root, "repo");
        Directory.CreateDirectory(folder);
        var paths = StoragePathDefaults.Create(root, Path.Combine(root, "selfclaw.db"), Path.Combine(root, "secrets"));
        try
        {
            var database = new SqliteDatabase(paths);
            var repository = new SqliteWorkspaceRepository(database);
            var dialogs = new FakeFileDialogService { WorkspaceFolder = folder };
            var selector = new WorkspaceSelectorViewModel(
                new ConversationWorkspaceService(repository),
                dialogs,
                new ImmediateUiDispatcher());

            var added = await selector.BrowseWorkspaceFolderAsync(ownerHandle: 7);

            added.Should().NotBeNull();
            added!.RootPath.Should().Be(folder);
            selector.SelectedWorkspaceRootPath.Should().Be(folder);
            selector.WorkspaceRoots.Should().ContainSingle().Which.Id.Should().Be(added.Id);

            dialogs.WorkspaceFolder = null;
            var cancelled = await selector.BrowseWorkspaceFolderAsync(ownerHandle: 7);
            cancelled.Should().BeNull();
        }
        finally
        {
            SqliteTestPools.ClearFor(paths.DatabasePath);
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    private sealed class RecordingHostNotificationService : IHostNotificationService
    {
        public List<(Guid ToolExecutionId, Guid? ConversationId, string Title, string Message)> Approvals { get; } = [];

        public void ShowToolApproval(Guid toolExecutionId, Guid? conversationId, string title, string message)
            => Approvals.Add((toolExecutionId, conversationId, title, message));

        public void ShowConversationCompleted(Guid conversationId, string title, string message) { }

        public void ShowSubagentContinuationFailed(Guid conversationId, string title, string message) { }

        public void ShowAutomationRunSucceeded(Guid taskId, Guid runId, string title, string message) { }

        public void ShowAutomationRunFailed(Guid taskId, Guid runId, string title, string message) { }

        public event EventHandler<HostNotificationActivation>? Activated
        {
            add { }
            remove { }
        }
    }

    private sealed class StubTerminalSessionFactory : ITerminalSessionFactory
    {
        public StubTerminalSession? Session { get; private set; }

        public ITerminalSession Create(string workingDirectory, int columns, int rows)
            => Session = new StubTerminalSession();
    }

    private sealed class StubTerminalSession : ITerminalSession
    {
        public event EventHandler<string>? OutputReceived;

        public event EventHandler<int?>? Exited
        {
            add { }
            remove { }
        }

        public void Start() { }

        public Task WriteInputAsync(string input, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public void Resize(int columns, int rows) { }

        public void EmitOutput(string text) => OutputReceived?.Invoke(this, text);

        public void Dispose() { }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
