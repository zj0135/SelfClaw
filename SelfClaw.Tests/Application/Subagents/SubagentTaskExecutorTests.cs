using SelfClaw.Application.Approvals;
using SelfClaw.Desktop.WebView.Bridges;
using SelfClaw.Desktop.WebView.Delivery;
using System.Runtime.CompilerServices;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using SelfClaw.Core.Interfaces;
using SelfClaw.Core.Models;
using SelfClaw.Core.Runtime;
using SelfClaw.Core.Runtime.Agent;
using SelfClaw.Application.Runtime;
using SelfClaw.Application.Subagents;
using SelfClaw.Infrastructure.Agents.Subagents.Persistence;
using SelfClaw.Infrastructure.Agents.Subagents.Runtime;
using SelfClaw.Infrastructure.Data.Sqlite;
using SelfClaw.Infrastructure.Data.Sqlite.Repositories;
using SelfClaw.Core.Options;
using SelfClaw.Tests.TestDoubles;
using static SelfClaw.Tests.TestDoubles.SubagentTaskTestData;

namespace SelfClaw.Tests.Application.Subagents;

public sealed class SubagentTaskExecutorTests : IDisposable
{
    private readonly string _rootPath = Path.Combine(
        Path.GetTempPath(),
        "SelfClawTests",
        Guid.NewGuid().ToString("N"));

    [Theory]
    [InlineData(RunCompletionStatus.Succeeded, SubagentTaskStatus.Succeeded, ConversationTurnStatus.Succeeded)]
    [InlineData(RunCompletionStatus.Truncated, SubagentTaskStatus.Failed, ConversationTurnStatus.Truncated)]
    public async Task ExecuteAsync_sends_only_isolated_child_input_and_records_all_events(
        RunCompletionStatus completionStatus,
        SubagentTaskStatus expectedTaskStatus,
        ConversationTurnStatus expectedTurnStatus)
    {
        var storagePaths = StoragePathDefaults.Create(
            _rootPath,
            Path.Combine(_rootPath, "selfclaw.db"),
            Path.Combine(_rootPath, "secrets"));
        var database = new SqliteDatabase(storagePaths);
        var conversations = new SqliteConversationRepository(database);
        var turns = new SqliteConversationTurnRepository(database);
        var inputs = new SqliteConversationInputRepository(database);
        var tasks = new SqliteSubagentTaskRepository(database, new SubagentCompletionEnvelopeFactory());
        await tasks.InitializeAsync();
        var task = await CreateRunningTaskAsync(conversations, tasks);
        var modelProfileId = task.ResolvedModelProfileId
            ?? throw new InvalidOperationException("The fixture task has no model profile.");
        var settings = new StubAiModelCatalog(modelProfileId)
        {
            EnabledModels = [new EnabledModelView(modelProfileId, "Test", "test", "Fixture")]
        };
        var preflight = new SubagentTaskPreflight(settings);
        var runtime = new RecordingRuntime(completionStatus);
        var executor = new SubagentTaskExecutor(
            conversations,
            turns,
            new SqliteConversationCompactionRepository(database),
            tasks,
            runtime,
            new ConversationTurnRecorder(
                conversations,
                turns,
                inputs,
                NullLogger<ConversationTurnRecorder>.Instance),
            new ToolApprovalCoordinator(),
            new SubagentTaskSnapshotSerializer(),
            preflight,
            new SubagentTaskExecutionRegistry(),
            NullLogger<SubagentTaskExecutor>.Instance);

        await executor.ExecuteAsync(task, CancellationToken.None);

        var request = runtime.Requests.Should().ContainSingle().Which.Should().BeOfType<DirectChatTurnRequest>().Subject;
        request.ConversationId.Should().Be(task.ChildConversationId);
        request.TurnId.Should().Be(task.ChildTurnId);
        request.ExecutionContext.Origin.Should().Be(DirectTurnOrigin.Subagent);
        request.Agent.SubagentIds.Should().BeEmpty();
        request.Messages.Should().ContainSingle()
            .Which.MarkdownContent.Should().Be(task.TaskText);
        request.Messages[0].Id.Should().NotBe(task.ChildTurnId);
        request.Messages[0].TurnId.Should().Be(task.ChildTurnId);
        request.Turns.Should().ContainSingle().Which.Status.Should().Be(ConversationTurnStatus.Running);
        var terminal = await tasks.GetAsync(task.ParentConversationId, task.Id)
            ?? throw new InvalidOperationException("The fixture task is missing.");
        terminal.Status.Should().Be(expectedTaskStatus);
        terminal.ErrorCode.Should().Be(completionStatus == RunCompletionStatus.Truncated ? "OutputTruncated" : null);
        terminal.FinalText.Should().Be("final answer");
        terminal.InputTokens.Should().Be(21);
        terminal.OutputTokens.Should().Be(8);
        var assistant = (await conversations.ListMessagesAsync(task.ChildConversationId))
            .Single(message => message.Role == MessageRole.Assistant);
        assistant.MarkdownContent.Should().Be("final answer");
        assistant.Id.Should().NotBe(task.ChildTurnId);
        assistant.TurnId.Should().Be(task.ChildTurnId);
        assistant.Status.Should().Be(MessageStatus.Sealed);
        var turn = (await turns.ListTurnsAsync(task.ChildConversationId)).Should().ContainSingle().Which;
        turn.Status.Should().Be(expectedTurnStatus);
        turn.Usage?.InputTokens.Should().Be(21);
        turn.Usage?.OutputTokens.Should().Be(8);
        turn.Usage?.TotalTokens.Should().BeNull();
        assistant.Segments.Should().SatisfyRespectively(
            segment => segment.Kind.Should().Be(MessageSegmentKind.Thinking),
            segment => segment.Kind.Should().Be(MessageSegmentKind.Text),
            segment => segment.Kind.Should().Be(MessageSegmentKind.ToolCall));
        var tool = (await conversations.ListToolExecutionsAsync(task.ChildConversationId)).Should().ContainSingle().Which;
        tool.Status.Should().Be(ToolExecutionStatus.Completed);
        tool.MessageId.Should().Be(assistant.Id);
        var delivery = await tasks.GetDeliveryAsync(task.ParentConversationId, task.Id)
            ?? throw new InvalidOperationException("The terminal task has no delivery.");
        delivery.Status.Should().Be(SubagentDeliveryStatus.Pending);
        using var envelope = JsonDocument.Parse(delivery.EnvelopeJson);
        envelope.RootElement.GetProperty("status").GetString().Should().Be(expectedTaskStatus.ToString());
        envelope.RootElement.GetProperty("taskId").GetGuid().Should().Be(task.Id);
    }

    [Fact]
    public async Task ExecuteAsync_classifies_a_running_parent_cancellation()
    {
        var storagePaths = StoragePathDefaults.Create(
            _rootPath,
            Path.Combine(_rootPath, "cancellation.db"),
            Path.Combine(_rootPath, "cancellation-secrets"));
        var database = new SqliteDatabase(storagePaths);
        var conversations = new SqliteConversationRepository(database);
        var turns = new SqliteConversationTurnRepository(database);
        var inputs = new SqliteConversationInputRepository(database);
        var tasks = new SqliteSubagentTaskRepository(database, new SubagentCompletionEnvelopeFactory());
        await tasks.InitializeAsync();
        var task = await CreateRunningTaskAsync(conversations, tasks);
        var modelProfileId = task.ResolvedModelProfileId
            ?? throw new InvalidOperationException("The fixture task has no model profile.");
        var runtime = new CancellingRuntime();
        var registry = new SubagentTaskExecutionRegistry();
        var executor = new SubagentTaskExecutor(
            conversations,
            turns,
            new SqliteConversationCompactionRepository(database),
            tasks,
            runtime,
            new ConversationTurnRecorder(
                conversations,
                turns,
                inputs,
                NullLogger<ConversationTurnRecorder>.Instance),
            new ToolApprovalCoordinator(),
            new SubagentTaskSnapshotSerializer(),
            new SubagentTaskPreflight(
                new StubAiModelCatalog(modelProfileId)
                {
                    EnabledModels = [new EnabledModelView(modelProfileId, "Test", "test", "Fixture")]
                }),
            registry,
            NullLogger<SubagentTaskExecutor>.Instance);

        var execution = executor.ExecuteAsync(task, CancellationToken.None);
        await runtime.Started.WaitAsync(TimeSpan.FromSeconds(5));
        await tasks.RequestCancellationAsync(
            task.ParentConversationId,
            task.Id,
            DateTimeOffset.UtcNow);
        registry.RequestCancellation(task.Id);
        var awaitExecution = () => execution;
        await awaitExecution.Should().ThrowAsync<OperationCanceledException>();

        var terminal = await tasks.GetAsync(task.ParentConversationId, task.Id)
            ?? throw new InvalidOperationException("The cancelled fixture task is missing.");
        terminal.Status.Should().Be(SubagentTaskStatus.Cancelled);
        terminal.ErrorCode.Should().Be(SubagentErrorCodes.CancelledByParent);
        (await tasks.GetDeliveryAsync(task.ParentConversationId, task.Id)).Should().NotBeNull();
    }

    [Fact]
    public async Task RecoverInterruptedAsync_terminalizes_a_previous_running_task_without_replaying_runtime()
    {
        var storagePaths = StoragePathDefaults.Create(
            _rootPath,
            Path.Combine(_rootPath, "recovery.db"),
            Path.Combine(_rootPath, "recovery-secrets"));
        var database = new SqliteDatabase(storagePaths);
        var conversations = new SqliteConversationRepository(database);
        var turns = new SqliteConversationTurnRepository(database);
        var inputs = new SqliteConversationInputRepository(database);
        var tasks = new SqliteSubagentTaskRepository(database, new SubagentCompletionEnvelopeFactory());
        await tasks.InitializeAsync();
        var task = await CreateRunningTaskAsync(conversations, tasks);
        var runtime = new RecordingRuntime();
        var executor = new SubagentTaskExecutor(
            conversations,
            turns,
            new SqliteConversationCompactionRepository(database),
            tasks,
            runtime,
            new ConversationTurnRecorder(
                conversations,
                turns,
                inputs,
                NullLogger<ConversationTurnRecorder>.Instance),
            new ToolApprovalCoordinator(),
            new SubagentTaskSnapshotSerializer(),
            new SubagentTaskPreflight(new StubAiModelCatalog()),
            new SubagentTaskExecutionRegistry(),
            NullLogger<SubagentTaskExecutor>.Instance);

        await executor.RecoverInterruptedAsync(task, CancellationToken.None);

        runtime.Requests.Should().BeEmpty();
        var terminal = await tasks.GetAsync(task.ParentConversationId, task.Id)
            ?? throw new InvalidOperationException("The interrupted fixture task is missing.");
        terminal.Status.Should().Be(SubagentTaskStatus.Interrupted);
        terminal.ErrorCode.Should().Be(SubagentErrorCodes.ProcessInterrupted);
        (await turns.ListTurnsAsync(task.ChildConversationId)).Should().ContainSingle().Which.Status.Should().Be(ConversationTurnStatus.Interrupted);
        (await conversations.ListMessagesAsync(task.ChildConversationId)).Should().ContainSingle().Which.Role.Should().Be(MessageRole.User);
        (await tasks.GetDeliveryAsync(task.ParentConversationId, task.Id)).Should().NotBeNull();
    }

    [Fact]
    public async Task BackgroundHost_recovers_running_without_replay_and_executes_queued_tasks()
    {
        var storagePaths = StoragePathDefaults.Create(
            _rootPath,
            Path.Combine(_rootPath, "host-recovery.db"),
            Path.Combine(_rootPath, "host-recovery-secrets"));
        var database = new SqliteDatabase(storagePaths);
        var conversations = new SqliteConversationRepository(database);
        var turns = new SqliteConversationTurnRepository(database);
        var inputs = new SqliteConversationInputRepository(database);
        var tasks = new SqliteSubagentTaskRepository(database, new SubagentCompletionEnvelopeFactory());
        await tasks.InitializeAsync();
        var interruptedCandidate = await CreateRunningTaskAsync(conversations, tasks);
        var queued = await CreateQueuedTaskAsync(conversations, tasks);
        var modelProfileId = queued.ResolvedModelProfileId
            ?? throw new InvalidOperationException("The queued fixture task has no model profile.");
        var runtime = new RecordingRuntime();
        var wakeSignal = new SubagentTaskWakeSignal();
        var executor = new SubagentTaskExecutor(
            conversations,
            turns,
            new SqliteConversationCompactionRepository(database),
            tasks,
            runtime,
            new ConversationTurnRecorder(
                conversations,
                turns,
                inputs,
                NullLogger<ConversationTurnRecorder>.Instance),
            new ToolApprovalCoordinator(),
            new SubagentTaskSnapshotSerializer(),
            new SubagentTaskPreflight(
                new StubAiModelCatalog(modelProfileId)
                {
                    EnabledModels = [new EnabledModelView(modelProfileId, "Test", "test", "Fixture")]
                }),
            new SubagentTaskExecutionRegistry(),
            NullLogger<SubagentTaskExecutor>.Instance);
        using var host = new SubagentTaskBackgroundHost(
            tasks,
            executor,
            wakeSignal,
            NullLogger<SubagentTaskBackgroundHost>.Instance);

        await host.StartAsync(CancellationToken.None);
        var recovered = await WaitForTerminalAsync(tasks, interruptedCandidate);
        var completed = await WaitForTerminalAsync(tasks, queued);
        await host.StopAsync(CancellationToken.None);

        recovered.Status.Should().Be(SubagentTaskStatus.Interrupted);
        completed.Status.Should().Be(SubagentTaskStatus.Succeeded);
        runtime.Requests.Should().ContainSingle()
            .Which.ConversationId.Should().Be(queued.ChildConversationId);
    }

    [Fact]
    public async Task BackgroundHost_keeps_claiming_after_a_transient_claim_failure()
    {
        var storagePaths = StoragePathDefaults.Create(
            _rootPath,
            Path.Combine(_rootPath, "host-retry.db"),
            Path.Combine(_rootPath, "host-retry-secrets"));
        var database = new SqliteDatabase(storagePaths);
        var conversations = new SqliteConversationRepository(database);
        var turns = new SqliteConversationTurnRepository(database);
        var inputs = new SqliteConversationInputRepository(database);
        var tasks = new SqliteSubagentTaskRepository(database, new SubagentCompletionEnvelopeFactory());
        await tasks.InitializeAsync();
        var queued = await CreateQueuedTaskAsync(conversations, tasks);
        var modelProfileId = queued.ResolvedModelProfileId
            ?? throw new InvalidOperationException("The queued fixture task has no model profile.");
        var runtime = new RecordingRuntime();
        var executor = new SubagentTaskExecutor(
            conversations,
            turns,
            new SqliteConversationCompactionRepository(database),
            tasks,
            runtime,
            new ConversationTurnRecorder(
                conversations,
                turns,
                inputs,
                NullLogger<ConversationTurnRecorder>.Instance),
            new ToolApprovalCoordinator(),
            new SubagentTaskSnapshotSerializer(),
            new SubagentTaskPreflight(
                new StubAiModelCatalog(modelProfileId)
                {
                    EnabledModels = [new EnabledModelView(modelProfileId, "Test", "test", "Fixture")]
                }),
            new SubagentTaskExecutionRegistry(),
            NullLogger<SubagentTaskExecutor>.Instance);
        var flakyTasks = new FlakySubagentExecutionStore(tasks).FailNextClaims(1);
        using var host = new SubagentTaskBackgroundHost(
            flakyTasks,
            executor,
            new SubagentTaskWakeSignal(),
            NullLogger<SubagentTaskBackgroundHost>.Instance);

        await host.StartAsync(CancellationToken.None);
        var completed = await WaitForTerminalAsync(tasks, queued);
        await host.StopAsync(CancellationToken.None);

        completed.Status.Should().Be(SubagentTaskStatus.Succeeded);
        flakyTasks.ClaimAttempts.Should().BeGreaterThanOrEqualTo(2);
    }

    public void Dispose()
    {
        if (Directory.Exists(_rootPath))
        {
            try
            {
                Directory.Delete(_rootPath, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    private static async Task<SubagentTaskRecord> WaitForTerminalAsync(
        SqliteSubagentTaskRepository tasks,
        SubagentTaskRecord task)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (true)
        {
            timeout.Token.ThrowIfCancellationRequested();
            var current = await tasks.GetAsync(task.ParentConversationId, task.Id, timeout.Token)
                ?? throw new InvalidOperationException("The fixture task is missing.");
            if (current.Status is SubagentTaskStatus.Succeeded
                or SubagentTaskStatus.Failed
                or SubagentTaskStatus.Cancelled
                or SubagentTaskStatus.Interrupted)
            {
                return current;
            }

            await Task.Delay(20, timeout.Token);
        }
    }

    private sealed class RecordingRuntime(RunCompletionStatus completionStatus = RunCompletionStatus.Succeeded) : IAgentChatRuntime
    {
        public List<ChatTurnRequest> Requests { get; } = [];

        public async IAsyncEnumerable<AgentStreamEvent> StreamTurnAsync(
            ChatTurnRequest request,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            yield return new RunStartedEvent("child", "fixture");
            yield return new AssistantThinkingDeltaEvent("thinking", "analysis");
            yield return new AssistantTextDeltaEvent("text", "final answer");
            yield return new ToolCallStartedEvent(
                "call-1",
                "read_file",
                "{}",
                ToolCallKind.Read,
                ToolSourceKind.BuiltIn);
            yield return new ToolCallCompletedEvent(
                "call-1",
                ToolCallStatus.Completed,
                "read",
                "content");
            yield return new UsageReportedEvent(new TurnUsage(InputTokens: 21, OutputTokens: 8));
            await Task.Yield();
            yield return new RunCompletedEvent(completionStatus, "final answer");
        }
    }

    private sealed class CancellingRuntime : IAgentChatRuntime
    {
        private readonly TaskCompletionSource _started = new(
            TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Started => _started.Task;

        public async IAsyncEnumerable<AgentStreamEvent> StreamTurnAsync(
            ChatTurnRequest request,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            yield return new RunStartedEvent("child", "fixture");
            _started.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }
    }
}
