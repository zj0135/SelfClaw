using SelfClaw.Application.ConversationInputs;
using SelfClaw.Infrastructure.AiProviders.Models;
using System.Runtime.CompilerServices;
using FluentAssertions;
using Microsoft.Extensions.AI;
using SelfClaw.Core.Interfaces;
using SelfClaw.Core.Models;
using SelfClaw.Core.Runtime;
using SelfClaw.Core.Runtime.Agent;
using SelfClaw.Desktop.WebView.Bridges;
using SelfClaw.Desktop.WebView.Delivery;
using SelfClaw.Infrastructure.Agents.Direct;
using SelfClaw.Infrastructure.Agents.Direct.Abstractions;
using SelfClaw.Infrastructure.Agents.Direct.Capabilities;
using SelfClaw.Infrastructure.Agents.Direct.Tools;
using SelfClaw.Infrastructure.Agents.Direct.Tools.Models;
using SelfClaw.Infrastructure.Attachments;
using SelfClaw.Tests.TestDoubles;

namespace SelfClaw.Tests.Infrastructure.Agents.Direct;

/// <summary>
/// P4.2/P4.5/P4.7 at the loop boundary: a steer never cancels the provider stream, never starts an
/// unstarted tool, keeps its claim order, and a batch that cannot fit the budget is held instead of
/// being silently trimmed.
/// </summary>
public sealed class DirectSteerLoopIntegrationTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    [Fact]
    public async Task A_steer_during_streaming_is_consumed_after_the_tool_unit_in_the_same_turn()
    {
        using var context = new ConversationTurnTestContext();
        await context.StartAsync();
        var provider = new SteerProvider { GateFirstStream = true };
        var runtime = CreateRuntime(context, provider, out var request);
        var recording = RecordAsync(runtime, request, context);
        await provider.FirstStreamStarted.Task.WaitAsync(Timeout);
        await context.SeedPendingSteerAsync("U1");
        provider.ReleaseFirstStream.TrySetResult();

        var result = await recording.WaitAsync(Timeout);

        result.Terminals.Should().Be(1);
        result.UsageReports.Should().Be(1);
        provider.Requests.Should().HaveCount(2);
        provider.Requests[1].Where(message => message.Role == ChatRole.User).Select(message => message.Text)
            .Should().Equal("U0", "U1");
        provider.Requests[1].SelectMany(message => message.Contents).OfType<TextReasoningContent>()
            .Should().ContainSingle().Which.ProtectedData.Should().Be("signature-A0");
        provider.Requests[1].SelectMany(message => message.Contents).OfType<FunctionResultContent>()
            .Select(item => item.CallId).Should().Equal("p");
        var messages = await context.Conversations.ListMessagesAsync(context.Conversation.Id);
        messages.Select(message => message.MarkdownContent).Should().Equal("U0", "A0 ", "U1", "done");
        messages.Should().OnlyContain(message => message.TurnId == context.Record.Id);
        (await context.Turns.ListTurnsAsync(context.Conversation.Id)).Single().Status.Should().Be(ConversationTurnStatus.Succeeded);
    }

    [Fact]
    public async Task Only_the_executing_tool_finishes_and_unstarted_calls_become_superseded_results_before_the_steer()
    {
        using var context = new ConversationTurnTestContext();
        await context.StartAsync();
        var executions = new List<string>();
        var toolAStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseA = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var provider = new SteerProvider { ToolNames = ["a", "b", "c"] };
        var steering = new PostClaimSeedSteering(context.InputSession, () => context.SeedPendingSteerAsync("U3"));
        var runtime = CreateRuntime(context, provider, out var request, tool => tool switch
        {
            "a" => async () =>
            {
                executions.Add("a");
                toolAStarted.TrySetResult();
                await releaseA.Task.WaitAsync(Timeout);
                return (object?)Result("a");
            },
            _ => () =>
            {
                executions.Add(tool);
                return Task.FromResult<object?>(Result(tool));
            }
        }, steering);
        var recording = RecordAsync(runtime, request, context);
        await toolAStarted.Task.WaitAsync(Timeout);
        await context.SeedPendingSteerAsync("U1", "U2");
        releaseA.TrySetResult();

        var result = await recording.WaitAsync(Timeout);

        executions.Should().Equal("a");
        var toolResults = provider.Requests[1].SelectMany(message => message.Contents).OfType<FunctionResultContent>().ToArray();
        toolResults.Select(item => item.CallId).Should().Equal("a", "b", "c");
        toolResults.Select(item => ((DirectToolResult)item.Result!).Status)
            .Should().Equal(ToolCallStatus.Completed, ToolCallStatus.Canceled, ToolCallStatus.Canceled);
        toolResults.Select(item => ((DirectToolResult)item.Result!).Detail)
            .Should().Equal("a", DirectToolInvoker.SupersededBySteerReason, DirectToolInvoker.SupersededBySteerReason);
        provider.Requests[1].Where(message => message.Role == ChatRole.User).Select(message => message.Text)
            .Should().Equal("U0", "U1", "U2", "U3");
        result.Boundaries.Should().Be(2, "the later steer waits for its own boundary instead of extending the claimed batch");
        result.Terminals.Should().Be(1);
        (await context.ScalarAsync("SELECT COUNT(*) FROM conversation_inputs WHERE status = 2;")).Should().Be(3L);
        (await context.ScalarAsync("SELECT COUNT(*) FROM conversation_inputs WHERE status <> 2;")).Should().Be(0L);
    }

    [Fact]
    public async Task A_pending_steer_without_new_tools_extends_the_same_turn_instead_of_ending_it()
    {
        using var context = new ConversationTurnTestContext();
        await context.StartAsync();
        var provider = new SteerProvider { ToolNames = [] };
        var runtime = CreateRuntime(context, provider, out var request);
        await context.SeedPendingSteerAsync("U1");

        var result = await RecordAsync(runtime, request, context).WaitAsync(Timeout);

        result.Terminals.Should().Be(1);
        provider.Requests.Should().ContainSingle("the pre-request boundary consumes the steer before the first provider call");
        provider.Requests[0].Where(message => message.Role == ChatRole.User).Select(message => message.Text)
            .Should().Equal("U0", "U1");
        (await context.Turns.ListTurnsAsync(context.Conversation.Id)).Single().Id.Should().Be(context.Record.Id);
    }

    [Fact]
    public async Task A_consumed_steer_does_not_grant_another_provider_request()
    {
        using var context = new ConversationTurnTestContext();
        await context.StartAsync();
        using var cancellation = new CancellationTokenSource();
        var executions = 0;
        var provider = new SteerProvider { ToolNames = ["p"], Endless = true };
        // The provider is endless by design. Running it to the request budget would mean 1024 SQLite progress
        // commits (which lock the database), so the turn is stopped once the steer has been consumed and the
        // loop has demonstrably continued: the accounting per round is what this case is about, and the
        // budget-exhaustion paths are covered by the in-memory loop and contract cases.
        const int observedRounds = 6;
        var runtime = CreateRuntime(context, provider, out var request, _ => () =>
        {
            var execution = Interlocked.Increment(ref executions);
            if (execution >= observedRounds) cancellation.Cancel();
            return Task.FromResult<object?>(Result($"ok-{execution}"));
        });
        await context.SeedPendingSteerAsync("U1");

        await Record.ExceptionAsync(() => RecordAsync(runtime, request, context, cancellation.Token)
            .WaitAsync(Timeout));

        executions.Should().BeGreaterThanOrEqualTo(observedRounds);
        // Every provider request either ran a tool batch or was the last one, so the consumed steer cannot
        // have bought an extra request: the count tracks the batches instead of exceeding them.
        provider.Requests.Should().HaveCount(executions, "a consumed steer does not grant another request");
        provider.Requests[^1].Where(message => message.Role == ChatRole.User).Select(message => message.Text)
            .Should().Contain("U1", "the consumed steer reached the prompt of a later request");
        (await context.ScalarAsync("SELECT status FROM conversation_inputs;")).Should().Be(2L);
    }

    [Fact]
    public async Task A_steer_batch_that_cannot_fit_the_context_budget_is_held_without_an_extra_provider_request()
    {
        using var context = new ConversationTurnTestContext();
        await context.StartAsync();
        var provider = new SteerProvider { ToolNames = [] };
        var runtime = CreateRuntime(context, provider, out var request, contextWindowTokens: 4200);
        await context.SeedPendingSteerAsync(new string('x', 20_000));

        var result = await RecordAsync(runtime, request, context).WaitAsync(Timeout);

        result.Terminals.Should().Be(1);
        result.Terminal!.ErrorMessage.Should().Contain("ContextBudgetExceeded");
        provider.Requests.Should().BeEmpty("the budget is checked before any provider request masks the failure");
        (await context.ScalarAsync("SELECT status FROM conversation_inputs;")).Should().Be(3L);
        (await context.ScalarAsync("SELECT reason_code FROM conversation_inputs;"))
            .Should().Be(ConversationInputReason.ContextBudgetExceeded);
        (await context.Turns.ListTurnsAsync(context.Conversation.Id)).Single().Status.Should().Be(ConversationTurnStatus.Failed);
    }

    [Theory]
    [InlineData(false, 5000, false)]
    [InlineData(true, 5000, false)]
    [InlineData(false, 7000, true)]
    [InlineData(true, 7000, true)]
    public async Task Steer_images_are_budgeted_before_consumption_including_after_a_final_answer(bool late, int window, bool fits)
    {
        using var context = new ConversationTurnTestContext();
        await context.StartAsync();
        var provider = new SteerProvider { ToolNames = [], GateFirstStream = late };
        var runtime = CreateRuntime(context, provider, out var request, contextWindowTokens: window);
        if (!late) await context.SeedPendingSteerWithAttachmentAsync("inspect image");
        var recording = RecordAsync(runtime, request, context);
        if (late)
        {
            await provider.FirstStreamStarted.Task.WaitAsync(Timeout);
            await context.SeedPendingSteerWithAttachmentAsync("inspect image");
            provider.ReleaseFirstStream.TrySetResult();
        }

        var result = await recording.WaitAsync(Timeout);

        result.Boundaries.Should().Be(fits ? 1 : 0);
        result.Terminal.Should().NotBeNull();
        result.Terminal.Status.Should().Be(fits || late ? RunCompletionStatus.Succeeded : RunCompletionStatus.Failed);
        provider.Requests.Should().HaveCount((late ? 1 : 0) + (fits ? 1 : 0));
        (await context.ScalarAsync("SELECT status FROM conversation_inputs;")).Should().Be(fits ? 2L : 3L);
        (await context.ScalarAsync("SELECT COUNT(*) FROM message_attachments;")).Should().Be(fits ? 1L : 0L);
        if (fits)
            provider.Requests[^1].SelectMany(message => message.Contents).OfType<DataContent>().Should().ContainSingle();
        else
            (await context.ScalarAsync("SELECT reason_code FROM conversation_inputs;")).Should().Be(ConversationInputReason.ContextBudgetExceeded);
    }

    [Fact]
    public async Task Consumed_user_inputs_restart_no_progress_detection_for_repeated_tools()
    {
        using var context = new ConversationTurnTestContext();
        await context.StartAsync();
        var executions = 0;
        const int rounds = 7;
        var provider = new SteerProvider { Endless = true, ToolRoundLimit = rounds };
        var runtime = CreateRuntime(context, provider, out var request, _ => async () =>
        {
            executions++;
            // Acceptance while a tool is executing cannot revoke its permit; the next request consumes it.
            if (executions < rounds) await context.SeedPendingSteerAsync($"Inspect again {executions}");
            return Result("unchanged");
        });

        var result = await RecordAsync(runtime, request, context).WaitAsync(Timeout);

        executions.Should().Be(rounds);
        result.Boundaries.Should().Be(rounds - 1);
        result.Terminal.Should().NotBeNull();
        result.Terminal.Status.Should().Be(RunCompletionStatus.Succeeded);
        provider.Requests.Should().HaveCount(rounds + 1);
        (await context.ScalarAsync("SELECT COUNT(*) FROM conversation_inputs WHERE status = 2;")).Should().Be((long)rounds - 1);
    }

    /// <summary>
    /// Mid-task an oversized steer fails the turn (above); after the final answer it must not: the answer is
    /// complete, so the input is held and the turn ends as it stood.
    /// </summary>
    [Fact]
    public async Task A_late_steer_that_cannot_fit_after_the_final_answer_is_held_and_the_answer_stands()
    {
        using var context = new ConversationTurnTestContext();
        await context.StartAsync();
        ConversationInputRecord? accepted = null;
        var provider = new SteerProvider { ToolNames = [] };
        var session = new AcceptOnSecondEmptyInputSession(context.InputSession, async () =>
            accepted = await PromoteSteerAsync(context, new string('x', 20_000)));
        var runtime = CreateRuntime(context, provider, out var request, contextWindowTokens: 4200, inputSession: session);

        var result = await RecordAsync(runtime, request, context).WaitAsync(Timeout);

        result.Terminals.Should().Be(1);
        result.Terminal!.Status.Should().Be(RunCompletionStatus.Succeeded);
        provider.Requests.Should().HaveCount(1, "the held steer buys no further request");
        var stored = (await context.Inputs.GetInputAsync(accepted!.Id))!;
        stored.Status.Should().Be(ConversationInputStatus.Held);
        (await context.ScalarAsync("SELECT reason_code FROM conversation_inputs;"))
            .Should().Be(ConversationInputReason.ContextBudgetExceeded);
        (await context.Turns.ListTurnsAsync(context.Conversation.Id)).Single().Status
            .Should().Be(ConversationTurnStatus.Succeeded);
    }

    [Fact]
    public async Task A_steer_accepted_during_the_final_close_check_is_still_consumed_this_turn()
    {
        using var context = new ConversationTurnTestContext();
        await context.StartAsync();
        ConversationInputRecord? accepted = null;
        var provider = new SteerProvider { ToolNames = [] };
        var session = new AcceptOnSecondEmptyInputSession(context.InputSession, async () =>
            accepted = await PromoteSteerAsync(context, "after-empty-check"));
        var runtime = CreateRuntime(context, provider, out var request, inputSession: session);

        var result = await RecordAsync(runtime, request, context).WaitAsync(Timeout);

        result.Terminals.Should().Be(1);
        provider.Requests.Should().HaveCount(2, "an accept before the atomic close must still join this turn");
        provider.Requests[1].Where(message => message.Role == ChatRole.User).Select(message => message.Text)
            .Should().Equal("U0", "after-empty-check");
        var stored = (await context.Inputs.GetInputAsync(accepted!.Id))!;
        stored.Status.Should().Be(ConversationInputStatus.Consumed);
        stored.Kind.Should().Be(ConversationInputKind.Steer);
        stored.ConsumedTurnId.Should().Be(context.Record.Id);
    }

    /// <summary>
    /// The circuit breaker's last request may not start another segment, so a steer it would claim has to be
    /// settled by the loop itself: leaving it claimed would keep the input invisible until the terminal commit.
    /// </summary>
    [Fact]
    public async Task A_steer_claimed_on_the_last_request_is_held_instead_of_left_claimed()
    {
        var limit = DirectTurnRun.MaximumProviderRequestsPerTurn;
        var executions = 0;
        var session = new ArmedInputSession();
        var provider = new ToolUntilFinalRequestProvider(limit, session.Arm);
        var function = AIFunctionFactory.Create(() => Result($"ok-{++executions}"), new AIFunctionFactoryOptions
        {
            Name = "p",
            Description = "Synthetic tool p.",
            ExcludeResultSchema = true,
            MarshalResult = (value, _, _) => ValueTask.FromResult(value)
        });
        var lease = new DirectTurnCapabilityLease([], [new DirectToolBinding(function, new(ToolCallKind.Other))],
            new Dictionary<Guid, string>(), []);
        var factory = new DirectAgentChatRuntimeTests.FakeChatClientFactory(provider);
        var request = ((DirectChatTurnRequest)DirectAgentChatRuntimeTests.CreateRequest(factory.Profile.Id))
            with { InputSession = session };
        var runtime = DirectAgentChatRuntimeTests.CreateRuntime(factory, new FixedResolver(lease));

        RunCompletedEvent? terminal = null;
        await foreach (var item in runtime.StreamTurnAsync(request))
        {
            if (item is RunCompletedEvent completed) terminal = completed;
        }

        executions.Should().Be(limit - 1, "every request but the last executed its batch");
        provider.Requests.Should().HaveCount(limit);
        session.Commits.Should().Be(0, "the last request cannot consume a boundary");
        session.HeldReasons.Should().ContainSingle().Which.Should().Be(ConversationInputReason.TurnFailed,
            "the batch the loop claimed must be settled before it returns");
        terminal.Should().NotBeNull();
        terminal.Status.Should().Be(RunCompletionStatus.Failed);
        terminal.ErrorMessage.Should().Contain("BudgetExhausted");
    }

    private static async Task<ConversationInputRecord> PromoteSteerAsync(ConversationTurnTestContext context, string prompt)
    {
        var accepted = await context.Inputs.AcceptAsync(new ConversationInputAcceptRequest(
            context.Conversation.Id, Guid.NewGuid().ToString("N"), prompt,
            new ConversationInputExecutionSnapshot("build", 1, AgentExecutionMode.Direct, Guid.NewGuid(), null, null,
                ToolPermissionMode.RequireApproval), null));
        accepted.Status.Should().Be(ConversationInputAcceptStatus.Accepted, accepted.Reason);
        var promoted = await context.Inputs.PromoteAsync(
            new ConversationInputPromoteRequest(accepted.Input!.Id, accepted.Input.Revision, context.Record.Id));
        promoted.Status.Should().Be(ConversationInputUpdateStatus.Applied);
        return promoted.Input!;
    }

    /// <summary>Accepts a steer exactly after the second empty plain boundary read, before the loop's atomic close.</summary>
    private sealed class AcceptOnSecondEmptyInputSession(DirectTurnInputSession inner, Func<Task> accept) : IDirectTurnInputSession
    {
        private int _empties;

        public async Task<ConversationInputBatch?> ReadBoundaryAsync(CancellationToken cancellationToken = default)
        {
            var batch = await inner.ReadBoundaryAsync(cancellationToken);
            if (batch is null && Interlocked.Increment(ref _empties) == 2)
            {
                await accept();
            }

            return batch;
        }

        public Task<ConversationInputBatch?> ReadFinalBoundaryAsync(CancellationToken cancellationToken = default)
            => inner.ReadFinalBoundaryAsync(cancellationToken);

        public Task<ConversationInputConsumption> WaitForCommitAsync(ConversationInputBatch batch, CancellationToken cancellationToken = default)
            => inner.WaitForCommitAsync(batch, cancellationToken);

        public Task HoldUnconsumedAsync(string reasonCode, CancellationToken cancellationToken = default)
            => inner.HoldUnconsumedAsync(reasonCode, cancellationToken);
    }

    private static DirectToolResult Result(string value)
        => new(ToolCallStatus.Completed, value, System.Text.Json.JsonSerializer.SerializeToElement(value), value);

    [Fact]
    public async Task A_length_stop_without_text_after_an_input_boundary_reports_failed_instead_of_an_empty_truncated_segment()
    {
        using var context = new ConversationTurnTestContext();
        await context.StartAsync();
        var provider = new LengthAfterBoundaryProvider();
        var runtime = CreateRuntime(context, provider, [], out var request);
        var recording = RecordAsync(runtime, request, context);
        await provider.FirstStreamStarted.Task.WaitAsync(Timeout);
        await context.SeedPendingSteerAsync("U1");
        provider.ReleaseFirstStream.TrySetResult();

        var result = await recording.WaitAsync(Timeout);

        provider.Requests.Should().HaveCount(2, "the claimed steer extends the turn with a second provider request");
        result.Boundaries.Should().Be(1);
        var terminal = result.Terminal.Should().BeOfType<RunCompletedEvent>().Subject;
        terminal.Status.Should().Be(RunCompletionStatus.Failed,
            "the segment after the boundary produced no text to resume from");
        terminal.FinalText.Should().BeNull("the terminal text describes the current segment only");
        terminal.ErrorMessage.Should().Contain("without producing any output");
        var assistant = (await context.Conversations.ListMessagesAsync(context.Conversation.Id))
            .Where(message => message.Role == MessageRole.Assistant);
        assistant.Select(message => message.MarkdownContent).Should().Equal(["A0 "],
            "the sealed segment before the boundary keeps its own text");
    }

    private static DirectAgentChatRuntime CreateRuntime(ConversationTurnTestContext context, SteerProvider provider,
        out DirectChatTurnRequest request, Func<string, Func<Task<object?>>>? tools = null,
        IDirectTurnSteering? steering = null, int? contextWindowTokens = null,
        IDirectTurnInputSession? inputSession = null)
        => CreateRuntime(context, provider, provider.ToolNames, out request, tools, steering, contextWindowTokens, inputSession);

    private static DirectAgentChatRuntime CreateRuntime(ConversationTurnTestContext context, IChatClient provider,
        IReadOnlyList<string> toolNames, out DirectChatTurnRequest request,
        Func<string, Func<Task<object?>>>? tools = null, IDirectTurnSteering? steering = null,
        int? contextWindowTokens = null, IDirectTurnInputSession? inputSession = null)
    {
        var session = inputSession ?? context.InputSession;
        var bindings = toolNames
            .Select(name =>
            {
                var invoke = tools?.Invoke(name) ?? (() => Task.FromResult<object?>(Result(name)));
                var function = AIFunctionFactory.Create(invoke, new AIFunctionFactoryOptions
                {
                    Name = name,
                    Description = $"Synthetic tool {name}.",
                    ExcludeResultSchema = true,
                    MarshalResult = (value, _, _) => ValueTask.FromResult(value)
                });
                return new DirectToolBinding(function, new(ToolCallKind.Other));
            })
            .ToArray();
        var lease = new DirectTurnCapabilityLease([], bindings, new Dictionary<Guid, string>(), []);
        var factory = new DirectAgentChatRuntimeTests.FakeChatClientFactory(provider, contextWindowTokens);
        request = new DirectChatTurnRequest(context.Record.Id, context.Conversation.Id, null, context.Agent,
            context.State.Messages, context.State.Turns, factory.Profile.Id, ToolPermissionMode.RequireApproval, null,
            new DirectTurnExecutionContext(DirectTurnOrigin.Interactive, null, null), InputSession: session,
            Steering: steering ?? context.InputSession);
        return DirectAgentChatRuntimeTests.CreateRuntime(factory, new FixedResolver(lease),
            attachmentContentReader: new AttachmentContentReader(context.Database.Paths));
    }

    private static async Task<RecordingResult> RecordAsync(DirectAgentChatRuntime runtime, DirectChatTurnRequest request,
        ConversationTurnTestContext context, CancellationToken cancellationToken = default)
    {
        var terminals = 0;
        var usageReports = 0;
        var boundaries = 0;
        RunCompletedEvent? terminal = null;
        await foreach (var item in runtime.StreamTurnAsync(request, cancellationToken))
        {
            if (item is RunCompletedEvent completed) { terminals++; terminal = completed; }
            if (item is UsageReportedEvent) usageReports++;
            if (item is TurnInputBoundaryEvent) boundaries++;
            await context.Recorder.ApplyEventAsync(context.State, context.Turn, item, context.Finalizer, cancellationToken);
        }

        return new RecordingResult(terminals, usageReports, boundaries, terminal);
    }

    private sealed record RecordingResult(int Terminals, int UsageReports, int Boundaries, RunCompletedEvent? Terminal);

    private sealed class FixedResolver(DirectTurnCapabilityLease lease) : IDirectTurnCapabilityResolver
    {
        public Task<DirectTurnCapabilityLease> ResolveAsync(DirectChatTurnRequest request, ToolImageCapability imageCapability, CancellationToken cancellationToken = default)
            => Task.FromResult(lease);
    }

    /// <summary>Seeds a later steer exactly after the first durable claim, before the loop reaches its boundary.</summary>
    private sealed class PostClaimSeedSteering(DirectTurnInputSession inner, Func<Task> afterFirstClaim) : IDirectTurnSteering
    {
        private int _claimed;

        public string? SteerBlockReason => inner.SteerBlockReason;
        public bool HasSupersedingSteer => inner.HasSupersedingSteer;

        public async Task<bool> TryBeginToolExecutionAsync(CancellationToken cancellationToken = default)
        {
            var admitted = await inner.TryBeginToolExecutionAsync(cancellationToken);
            if (!admitted && Interlocked.Exchange(ref _claimed, 1) == 0)
            {
                await afterFirstClaim();
            }

            return admitted;
        }

        public Task WaitForSteerPulseAsync(CancellationToken cancellationToken = default)
            => inner.WaitForSteerPulseAsync(cancellationToken);

        public Task SetSteerPolicyAsync(string? blockReason, CancellationToken cancellationToken = default)
            => inner.SetSteerPolicyAsync(blockReason, cancellationToken);
    }

    /// <summary>First request answers with text, the post-boundary request stops at the cap without text.</summary>
    private sealed class LengthAfterBoundaryProvider : IChatClient
    {
        internal List<ChatMessage[]> Requests { get; } = [];
        internal TaskCompletionSource FirstStreamStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource ReleaseFirstStream { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages,
            ChatOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            Requests.Add(messages.ToArray());
            if (Requests.Count == 1)
            {
                yield return new ChatResponseUpdate(ChatRole.Assistant, [new TextContent("A0 ")])
                { FinishReason = ChatFinishReason.Stop };
                FirstStreamStarted.TrySetResult();
                await ReleaseFirstStream.Task.WaitAsync(cancellationToken);
                yield return new ChatResponseUpdate(ChatRole.Assistant,
                    [new UsageContent(new UsageDetails { InputTokenCount = 10, OutputTokenCount = 2 })]);
                yield break;
            }

            yield return new ChatResponseUpdate(ChatRole.Assistant, [])
            { FinishReason = ChatFinishReason.Length };
            yield return new ChatResponseUpdate(ChatRole.Assistant,
                [new UsageContent(new UsageDetails { InputTokenCount = 20, OutputTokenCount = 0 })]);
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private sealed class SteerProvider : IChatClient
    {
        internal List<ChatMessage[]> Requests { get; } = [];
        internal IReadOnlyList<string> ToolNames { get; init; } = ["p"];
        internal bool GateFirstStream { get; init; }
        internal bool Endless { get; init; }
        internal int? ToolRoundLimit { get; init; }
        internal TaskCompletionSource FirstStreamStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource ReleaseFirstStream { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages,
            ChatOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            Requests.Add(messages.ToArray());
            var request = Requests.Count;
            if (request == 1)
            {
                yield return new ChatResponseUpdate(ChatRole.Assistant,
                [
                    new TextReasoningContent("think") { ProtectedData = "signature-A0" },
                    new TextContent("A0 ")
                ]);
                if (GateFirstStream)
                {
                    FirstStreamStarted.TrySetResult();
                    await ReleaseFirstStream.Task.WaitAsync(cancellationToken);
                }

                if (ToolNames.Count > 0)
                {
                    yield return new ChatResponseUpdate(ChatRole.Assistant,
                        ToolNames.Select(name => new FunctionCallContent(name, name, new Dictionary<string, object?>())).ToArray())
                    { FinishReason = ChatFinishReason.ToolCalls };
                }
                else
                {
                    yield return new ChatResponseUpdate(ChatRole.Assistant, [new TextContent("done")])
                    { FinishReason = ChatFinishReason.Stop };
                }
            }
            else if (Endless && (ToolRoundLimit is null || request <= ToolRoundLimit))
            {
                yield return new ChatResponseUpdate(ChatRole.Assistant,
                    [new FunctionCallContent($"call-{request}", ToolNames[0], new Dictionary<string, object?>())])
                { FinishReason = ChatFinishReason.ToolCalls };
            }
            else
            {
                yield return new ChatResponseUpdate(ChatRole.Assistant, [new TextContent("done")])
                { FinishReason = ChatFinishReason.Stop };
            }

            yield return new ChatResponseUpdate(ChatRole.Assistant,
                [new UsageContent(new UsageDetails { InputTokenCount = request * 10, OutputTokenCount = request * 2 })]);
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    /// <summary>Tool calls until the request budget, then one plain answer: nothing new to execute.</summary>
    private sealed class ToolUntilFinalRequestProvider(int limit, Action onFinalRequest) : IChatClient
    {
        internal List<ChatMessage[]> Requests { get; } = [];

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages,
            ChatOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            Requests.Add(messages.ToArray());
            var request = Requests.Count;
            if (request < limit)
            {
                yield return new ChatResponseUpdate(ChatRole.Assistant,
                    [new FunctionCallContent($"call-{request}", "p", new Dictionary<string, object?>())])
                { MessageId = $"message-{request}", FinishReason = ChatFinishReason.ToolCalls };
            }
            else
            {
                // The steer only becomes acceptable once this answer is on its way to the loop, which is the
                // window in which the breaker's last request would claim it.
                onFinalRequest();
                yield return new ChatResponseUpdate(ChatRole.Assistant, [new TextContent("final")])
                { MessageId = $"message-{request}", FinishReason = ChatFinishReason.Stop };
            }

            await Task.CompletedTask;
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    /// <summary>A steer intake that only starts offering a batch once the test arms it.</summary>
    private sealed class ArmedInputSession : IDirectTurnInputSession
    {
        private bool _armed;

        internal List<string> HeldReasons { get; } = [];
        internal int Commits { get; private set; }

        internal void Arm() => _armed = true;

        public Task<ConversationInputBatch?> ReadBoundaryAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(_armed ? Batch() : null);

        public Task<ConversationInputBatch?> ReadFinalBoundaryAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<ConversationInputBatch?>(null);

        public Task<ConversationInputConsumption> WaitForCommitAsync(ConversationInputBatch batch,
            CancellationToken cancellationToken = default)
        {
            Commits++;
            throw new InvalidOperationException("The last request cannot consume an input boundary.");
        }

        public Task HoldUnconsumedAsync(string reasonCode, CancellationToken cancellationToken = default)
        {
            HeldReasons.Add(reasonCode);
            return Task.CompletedTask;
        }

        private static ConversationInputBatch Batch()
            => new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
                [new ConversationInputItem(Guid.NewGuid(), 1, 1, Guid.NewGuid(), "late steer")]);
    }
}
