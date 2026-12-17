using FluentAssertions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using SelfClaw.Application.Approvals;
using SelfClaw.Application.ConversationInputs;
using SelfClaw.Application.Lifecycle;
using SelfClaw.Application.Questions;
using SelfClaw.Application.Runtime;
using SelfClaw.Application.Terminal;
using SelfClaw.Core.Interfaces;
using SelfClaw.Core.Models;
using SelfClaw.Core.Runtime;
using SelfClaw.Tests.TestDoubles;

namespace SelfClaw.Tests.Application.Lifecycle;

public sealed class AppLifecycleCoordinatorTests
{
    [Fact]
    public async Task RequestShutdownAsync_executes_five_step_shutdown_order_and_marks_completed()
    {
        var events = new List<string>();
        var approvals = new ToolApprovalCoordinator();
        var questions = new UserQuestionCoordinator();
        using var runs = new ConversationRunCoordinator(
            new EmptyConversationInputRepository(),
            new EmptyConversationInputSteeringStore(),
            new ConversationInputChangeNotifier(),
            NullLogger<ConversationRunCoordinator>.Instance);
        await using var terminal = new TerminalSessionController(
            new RecordingTerminalSessionFactory(events),
            new ImmediateUiDispatcher(),
            new ManualUiTimerFactory());
        await terminal.MarkViewReadyAsync();
        await terminal.SetOpenAsync(true, Path.GetTempPath());

        var approvalTask = approvals.RequestApprovalAsync(new ToolApprovalRequest(
            Guid.NewGuid(), "run_command", "Run", "Run command", "{}", Guid.NewGuid()));
        var questionTask = questions.RequestAnswerAsync(new UserQuestionRequest(
            Guid.NewGuid(),
            [new UserQuestionPrompt(Guid.NewGuid(), "Q", "Header", [new UserQuestionOption("A", "Desc")], false)],
            Guid.NewGuid(),
            Guid.NewGuid()));

        var hook = new RecordingShellShutdownHook(events);
        var host = new RecordingHost(events);
        var coordinator = new AppLifecycleCoordinator(runs, approvals, questions, terminal, [hook]);

        var first = coordinator.RequestShutdownAsync(host, Task.CompletedTask, exitCode: 0);
        var second = coordinator.RequestShutdownAsync(host, Task.CompletedTask, exitCode: 0);
        second.Should().BeSameAs(first);
        await first;

        coordinator.IsShuttingDown.Should().BeTrue();
        coordinator.IsShutdownCompleted.Should().BeTrue();
        (await approvalTask).Should().Be(ToolApprovalDecision.Denied);
        (await questionTask).Skipped.Should().BeTrue();
        hook.LastExitCode.Should().Be(0);

        events.Should().ContainInOrder(
            "hook:stop-admissions",
            "host:stop",
            "hook:release-ui",
            "host:dispose",
            "hook:stop-shell:0");
        events.IndexOf("terminal:dispose").Should().BeGreaterThan(events.IndexOf("hook:stop-admissions"));
        events.IndexOf("terminal:dispose").Should().BeLessThan(events.IndexOf("hook:release-ui"));
    }

    [Fact]
    public async Task RequestShutdownAsync_on_timeout_cancels_active_work_releases_ui_and_stops_shell_with_error_code()
    {
        var events = new List<string>();
        var approvals = new ToolApprovalCoordinator();
        var questions = new UserQuestionCoordinator();
        using var runs = new ConversationRunCoordinator(
            new EmptyConversationInputRepository(),
            new EmptyConversationInputSteeringStore(),
            new ConversationInputChangeNotifier(),
            NullLogger<ConversationRunCoordinator>.Instance);
        await using var terminal = new TerminalSessionController(
            new RecordingTerminalSessionFactory(events),
            new ImmediateUiDispatcher(),
            new ManualUiTimerFactory());

        var hook = new RecordingShellShutdownHook(events) { HangAdmissionsUntilCancelled = true };
        var host = new RecordingHost(events);
        var coordinator = new AppLifecycleCoordinator(
            runs,
            approvals,
            questions,
            terminal,
            [hook],
            TimeSpan.FromMilliseconds(50));

        await coordinator.RequestShutdownAsync(host, exitCode: 0);

        coordinator.IsShutdownCompleted.Should().BeFalse();
        hook.AdmissionsCancellationObserved.Should().BeTrue();
        hook.LastExitCode.Should().Be(-1);
        events.Should().Contain("hook:release-ui");
        events.Should().NotContain("host:dispose");
        events.Should().EndWith("hook:stop-shell:-1");
    }

    [Fact]
    public async Task RunEmergencyCleanup_synchronously_rejects_approvals_dismisses_questions_and_invokes_shell_hook()
    {
        var events = new List<string>();
        var approvals = new ToolApprovalCoordinator();
        var questions = new UserQuestionCoordinator();
        using var runs = new ConversationRunCoordinator(
            new EmptyConversationInputRepository(),
            new EmptyConversationInputSteeringStore(),
            new ConversationInputChangeNotifier(),
            NullLogger<ConversationRunCoordinator>.Instance);
        await using var terminal = new TerminalSessionController(
            new RecordingTerminalSessionFactory(events),
            new ImmediateUiDispatcher(),
            new ManualUiTimerFactory());

        var approvalTask = approvals.RequestApprovalAsync(new ToolApprovalRequest(
            Guid.NewGuid(), "run_command", "Run", "Run command", "{}", Guid.NewGuid()));
        var questionTask = questions.RequestAnswerAsync(new UserQuestionRequest(
            Guid.NewGuid(),
            [new UserQuestionPrompt(Guid.NewGuid(), "Q", "Header", [new UserQuestionOption("A", "Desc")], false)],
            Guid.NewGuid(),
            Guid.NewGuid()));

        var hook = new RecordingShellShutdownHook(events);
        var coordinator = new AppLifecycleCoordinator(runs, approvals, questions, terminal, [hook]);

        coordinator.RunEmergencyCleanup();

        (await approvalTask).Should().Be(ToolApprovalDecision.Denied);
        (await questionTask).Skipped.Should().BeTrue();
        events.Should().ContainSingle().Which.Should().Be("hook:emergency");
    }

    private sealed class RecordingShellShutdownHook(List<string> events) : IShellShutdownHook
    {
        public bool HangAdmissionsUntilCancelled { get; init; }
        public bool AdmissionsCancellationObserved { get; private set; }
        public int? LastExitCode { get; private set; }

        public async Task StopAdmissionsAsync(CancellationToken cancellationToken)
        {
            events.Add("hook:stop-admissions");
            if (!HangAdmissionsUntilCancelled)
            {
                return;
            }

            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                AdmissionsCancellationObserved = true;
                throw;
            }
        }

        public void ReleaseUi() => events.Add("hook:release-ui");

        public void StopShell(int exitCode)
        {
            LastExitCode = exitCode;
            events.Add($"hook:stop-shell:{exitCode}");
        }

        public void OnEmergencyCleanup() => events.Add("hook:emergency");
    }

    private sealed class RecordingHost(List<string> events) : IHost, IAsyncDisposable
    {
        public IServiceProvider Services => throw new NotSupportedException();
        public Task StartAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task StopAsync(CancellationToken cancellationToken = default)
        {
            events.Add("host:stop");
            return Task.CompletedTask;
        }

        public void Dispose() => events.Add("host:dispose");

        public ValueTask DisposeAsync()
        {
            events.Add("host:dispose");
            return ValueTask.CompletedTask;
        }
    }

    private sealed class RecordingTerminalSessionFactory(List<string> events) : ITerminalSessionFactory
    {
        public ITerminalSession Create(string workingDirectory, int columns, int rows)
            => new RecordingTerminalSession(events);
    }

    private sealed class RecordingTerminalSession(List<string> events) : ITerminalSession
    {
        public event EventHandler<string>? OutputReceived { add { } remove { } }
        public event EventHandler<int?>? Exited { add { } remove { } }
        public void Start() { }
        public Task WriteInputAsync(string input, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void Resize(int columns, int rows) { }
        public void Dispose() => events.Add("terminal:dispose");
        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
