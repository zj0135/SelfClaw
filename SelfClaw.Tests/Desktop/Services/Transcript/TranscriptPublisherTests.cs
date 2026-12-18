using System.Text.Json;
using System.Windows.Threading;
using FluentAssertions;
using SelfClaw.Desktop.Services.Threading;
using SelfClaw.Desktop.Services.Transcript;
using SelfClaw.Desktop.Services.WebView;
using SelfClaw.Core.Options;
using SelfClaw.Presentation.Transcript;
using SelfClaw.Tests.TestDoubles;

namespace SelfClaw.Tests.Desktop.Services.Transcript;

public sealed class TranscriptPublisherTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Dispose_drops_publication_already_queued_from_a_background_thread(bool streaming)
        => WpfDispatcherTest.RunAsync(async () =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            var uiDispatcher = new WpfUiDispatcher(dispatcher);
            var timerFactory = new WpfUiTimerFactory(dispatcher);
            var messages = new List<string>();
            var channel = new WebViewHostChannel();
            using var delivery = new TranscriptDelivery(channel, timerFactory);
            channel.Attach(messages.Add);
            channel.MarkReady();
            var captures = 0;
            using var chatSession = new ChatSessionViewModel(
                new TranscriptProjection(StoragePathDefaults.CreateDefault(), new WebViewVirtualHostAssetResolver()),
                uiDispatcher,
                timerFactory,
                autoScroll => { captures++; return CreateRequest("current", autoScroll); });
            chatSession.RenderStateChanged += delivery.Publish;
            var failures = new List<Exception>();
            DispatcherUnhandledExceptionEventHandler onFailure = (_, args) => { failures.Add(args.Exception); args.Handled = true; };
            dispatcher.UnhandledException += onFailure;
            try
            {
                // Keep the dispatcher paused until publication is queued, then dispose before it can run.
                Task.Run(() =>
                {
                    if (streaming) chatSession.RequestStreamingPublish(false);
                    else chatSession.PublishNow(false);
                }).GetAwaiter().GetResult();
                chatSession.Dispose();
                await dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                failures.Should().BeEmpty();
                captures.Should().Be(0);
                messages.Should().BeEmpty();
            }
            finally
            {
                dispatcher.UnhandledException -= onFailure;
            }
        });

    [Fact]
    public void PublishNow_flushes_the_latest_pending_streaming_snapshot()
    {
        var hostMessages = new List<string>();
        var channel = new WebViewHostChannel();
        var uiDispatcher = new ImmediateUiDispatcher();
        var timerFactory = new ManualUiTimerFactory();
        using var delivery = new TranscriptDelivery(channel, timerFactory);
        channel.Attach(hostMessages.Add);
        channel.MarkReady();
        var storageRoot = Path.Combine(Path.GetTempPath(), "SelfClawTests", Guid.NewGuid().ToString("N"));
        var projection = new TranscriptProjection(
            StoragePathDefaults.Create(
                storageRoot,
                Path.Combine(storageRoot, "selfclaw.db"),
                Path.Combine(storageRoot, "secrets")),
            new WebViewVirtualHostAssetResolver());
        var agentName = "first";
        using var chatSession = new ChatSessionViewModel(
            projection,
            uiDispatcher,
            timerFactory,
            autoScroll => CreateRequest(agentName, autoScroll));
        chatSession.RenderStateChanged += delivery.Publish;

        chatSession.RequestStreamingPublish(false);
        delivery.Acknowledge(ReadRevision(hostMessages[^1])).Should().BeTrue();
        agentName = "latest";
        chatSession.RequestStreamingPublish(false);
        chatSession.PublishNow(true);

        hostMessages.Should().HaveCount(2);
        using var payload = JsonDocument.Parse(hostMessages[^1]);
        payload.RootElement.GetProperty("selectedAgentName").GetString().Should().Be("latest");
        payload.RootElement.GetProperty("autoScroll").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public void Coalesced_streaming_publish_flushes_when_the_ui_timer_ticks()
    {
        var hostMessages = new List<string>();
        var channel = new WebViewHostChannel();
        var uiDispatcher = new ImmediateUiDispatcher();
        var timerFactory = new ManualUiTimerFactory();
        using var delivery = new TranscriptDelivery(channel, timerFactory);
        channel.Attach(hostMessages.Add);
        channel.MarkReady();
        var agentName = "first";
        using var chatSession = new ChatSessionViewModel(
            new TranscriptProjection(StoragePathDefaults.CreateDefault(), new WebViewVirtualHostAssetResolver()),
            uiDispatcher,
            timerFactory,
            autoScroll => CreateRequest(agentName, autoScroll));
        chatSession.RenderStateChanged += delivery.Publish;

        chatSession.RequestStreamingPublish(false);
        delivery.Acknowledge(ReadRevision(hostMessages.Single())).Should().BeTrue();
        agentName = "coalesced";
        chatSession.RequestStreamingPublish(true);

        hostMessages.Should().ContainSingle();
        var streamingTimer = timerFactory.Timers[1];
        streamingTimer.IsRunning.Should().BeTrue();
        streamingTimer.FireTick().Should().BeTrue();

        hostMessages.Should().HaveCount(2);
        using var payload = JsonDocument.Parse(hostMessages[^1]);
        payload.RootElement.GetProperty("selectedAgentName").GetString().Should().Be("coalesced");
        payload.RootElement.GetProperty("autoScroll").GetBoolean().Should().BeTrue();
        streamingTimer.IsRunning.Should().BeFalse();
    }

    [Fact]
    public void Ready_replays_only_the_latest_state_published_through_the_presentation_module()
    {
        var hostMessages = new List<string>();
        var channel = new WebViewHostChannel();
        var uiDispatcher = new ImmediateUiDispatcher();
        var timerFactory = new ManualUiTimerFactory();
        using var delivery = new TranscriptDelivery(channel, timerFactory);
        channel.Attach(hostMessages.Add);
        var storageRoot = Path.Combine(Path.GetTempPath(), "SelfClawTests", Guid.NewGuid().ToString("N"));
        var projection = new TranscriptProjection(
            StoragePathDefaults.Create(
                storageRoot,
                Path.Combine(storageRoot, "selfclaw.db"),
                Path.Combine(storageRoot, "secrets")),
            new WebViewVirtualHostAssetResolver());
        var agentName = "first";
        using var chatSession = new ChatSessionViewModel(
            projection,
            uiDispatcher,
            timerFactory,
            autoScroll => CreateRequest(agentName, autoScroll));
        chatSession.RenderStateChanged += delivery.Publish;

        chatSession.PublishNow(false);
        agentName = "latest";
        chatSession.PublishNow(false);
        channel.MarkReady();

        hostMessages.Should().ContainSingle();
        using var payload = JsonDocument.Parse(hostMessages[0]);
        payload.RootElement.GetProperty("selectedAgentName").GetString().Should().Be("latest");
    }

    [Fact]
    public void Publish_delivers_the_provisional_continuation_flag_on_both_replace_and_patch()
    {
        var hostMessages = new List<string>();
        var channel = new WebViewHostChannel();
        var uiDispatcher = new ImmediateUiDispatcher();
        var timerFactory = new ManualUiTimerFactory();
        using var delivery = new TranscriptDelivery(channel, timerFactory);
        channel.Attach(hostMessages.Add);
        channel.MarkReady();
        var storageRoot = Path.Combine(Path.GetTempPath(), "SelfClawTests", Guid.NewGuid().ToString("N"));
        var projection = new TranscriptProjection(
            StoragePathDefaults.Create(
                storageRoot,
                Path.Combine(storageRoot, "selfclaw.db"),
                Path.Combine(storageRoot, "secrets")),
            new WebViewVirtualHostAssetResolver());
        var request = CreateRequest("build", false) with { IsBusy = true, IsContinuation = true };
        using var chatSession = new ChatSessionViewModel(
            projection,
            uiDispatcher,
            timerFactory,
            _ => request);
        chatSession.RenderStateChanged += delivery.Publish;

        chatSession.PublishNow(false);

        using var payload = JsonDocument.Parse(hostMessages.Single());
        payload.RootElement.GetProperty("type").GetString().Should().Be("replaceState");
        payload.RootElement.GetProperty("isBusy").GetBoolean().Should().BeTrue();
        payload.RootElement.GetProperty("isContinuation").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public void Publish_patches_a_no_output_turn_outcome_without_inserting_an_assistant()
    {
        var sent = new List<string>();
        var channel = new WebViewHostChannel();
        var uiDispatcher = new ImmediateUiDispatcher();
        var timerFactory = new ManualUiTimerFactory();
        using var delivery = new TranscriptDelivery(channel, timerFactory);
        channel.Attach(sent.Add);
        channel.MarkReady();
        var now = DateTimeOffset.UtcNow;
        var turn = new SelfClaw.Core.Models.ConversationTurnRecord(Guid.NewGuid(), Guid.NewGuid(),
            SelfClaw.Core.Runtime.AgentExecutionMode.Direct, SelfClaw.Core.Runtime.DirectTurnOrigin.Interactive,
            SelfClaw.Core.Models.ConversationTurnStatus.Running, now);
        var request = CreateRequest("build", false) with { Turns = [turn] };
        using var chatSession = new ChatSessionViewModel(
            new TranscriptProjection(StoragePathDefaults.CreateDefault(), new WebViewVirtualHostAssetResolver()),
            uiDispatcher,
            timerFactory,
            _ => request);
        chatSession.RenderStateChanged += delivery.Publish;
        chatSession.PublishNow(false);
        delivery.Acknowledge(ReadRevision(sent.Single())).Should().BeTrue();
        request = request with { Turns = [turn with { Status = SelfClaw.Core.Models.ConversationTurnStatus.Failed, ErrorMessage = "no output", CompletedAtUtc = now }] };
        chatSession.PublishNow(false);
        using var payload = JsonDocument.Parse(sent.Last());
        payload.RootElement.GetProperty("type").GetString().Should().Be("patchState");
        var changed = payload.RootElement.GetProperty("upsertItems").EnumerateArray().Single();
        changed.GetProperty("kind").GetString().Should().Be("turn-outcome");
        changed.GetProperty("role").GetString().Should().Be("system");
        changed.GetProperty("turnOutcome").GetProperty("errorMessage").GetString().Should().Be("no output");
        changed.GetProperty("segments").GetArrayLength().Should().Be(0);
    }

    [Fact]
    public void Publish_delivers_the_usage_summary_on_both_replace_and_patch()
    {
        var sent = new List<string>();
        var channel = new WebViewHostChannel();
        var uiDispatcher = new ImmediateUiDispatcher();
        var timerFactory = new ManualUiTimerFactory();
        using var delivery = new TranscriptDelivery(channel, timerFactory);
        channel.Attach(sent.Add);
        channel.MarkReady();
        var now = DateTimeOffset.UtcNow;
        var firstTurn = UsageTurn(now, inputTokens: 1_000, outputTokens: 100);
        var request = CreateRequest("build", false) with { Turns = [firstTurn] };
        using var chatSession = new ChatSessionViewModel(
            new TranscriptProjection(StoragePathDefaults.CreateDefault(), new WebViewVirtualHostAssetResolver()),
            uiDispatcher,
            timerFactory,
            _ => request);
        chatSession.RenderStateChanged += delivery.Publish;

        chatSession.PublishNow(false);
        delivery.Acknowledge(ReadRevision(sent.Single())).Should().BeTrue();

        using var replace = JsonDocument.Parse(sent.Single());
        replace.RootElement.GetProperty("type").GetString().Should().Be("replaceState");
        AssertUsage(replace.RootElement.GetProperty("usage"), 1_000, 100, 1_000);

        request = request with { Turns = [firstTurn, UsageTurn(now.AddMinutes(1), inputTokens: 500, outputTokens: 50)] };
        chatSession.PublishNow(false);

        using var patch = JsonDocument.Parse(sent.Last());
        patch.RootElement.GetProperty("type").GetString().Should().Be("patchState");
        AssertUsage(patch.RootElement.GetProperty("usage"), 1_500, 150, 500);
    }

    [Fact]
    public void Publish_delivers_the_todo_plan_on_both_replace_and_patch()
    {
        var sent = new List<string>();
        var channel = new WebViewHostChannel();
        var uiDispatcher = new ImmediateUiDispatcher();
        var timerFactory = new ManualUiTimerFactory();
        using var delivery = new TranscriptDelivery(channel, timerFactory);
        channel.Attach(sent.Add);
        channel.MarkReady();
        var now = DateTimeOffset.UtcNow;
        var conversationId = Guid.NewGuid();
        var messageId = Guid.NewGuid();
        var toolRunId = Guid.NewGuid();
        var turn = new SelfClaw.Core.Models.ConversationTurnRecord(Guid.NewGuid(), conversationId,
            SelfClaw.Core.Runtime.AgentExecutionMode.Direct, SelfClaw.Core.Runtime.DirectTurnOrigin.Interactive,
            SelfClaw.Core.Models.ConversationTurnStatus.Succeeded, now, now.AddSeconds(5));
        var message = new SelfClaw.Core.Models.MessageRecord(messageId, conversationId, turn.Id, 1,
            SelfClaw.Core.Models.MessageRole.Assistant, "answer", SelfClaw.Core.Models.MessageStatus.Sealed, now, now,
            Segments:
            [
                new SelfClaw.Core.Models.MessageSegmentRecord(messageId, 0,
                    SelfClaw.Core.Models.MessageSegmentKind.ToolCall, null, toolRunId)
            ]);
        var toolRun = new SelfClaw.Core.Models.ToolExecutionRecord(toolRunId, conversationId,
            SelfClaw.Core.Runtime.Tooling.TodoPlanRules.ToolName,
            """{"todos":[{"content":"投影计划","status":"in_progress","activeForm":"投影计划"}]}""",
            SelfClaw.Core.Models.ToolExecutionStatus.Completed, "Updated plan (0/1)", "call-1", 8, now, now,
            MessageId: messageId);
        var request = CreateRequest("build", false) with { Messages = [message], Turns = [turn], ToolRuns = [toolRun] };
        using var chatSession = new ChatSessionViewModel(
            new TranscriptProjection(StoragePathDefaults.CreateDefault(), new WebViewVirtualHostAssetResolver()),
            uiDispatcher,
            timerFactory,
            _ => request);
        chatSession.RenderStateChanged += delivery.Publish;

        chatSession.PublishNow(false);
        delivery.Acknowledge(ReadRevision(sent.Single())).Should().BeTrue();

        using (var replace = JsonDocument.Parse(sent.Single()))
        {
            replace.RootElement.GetProperty("type").GetString().Should().Be("replaceState");
            AssertTodoPlan(replace.RootElement.GetProperty("todo"));
            replace.RootElement.GetProperty("items")[0].GetProperty("segments")[0]
                .GetProperty("kind").GetString().Should().Be("todo");
        }

        request = request with { SelectedAgentName = "next" };
        chatSession.PublishNow(false);

        using var patch = JsonDocument.Parse(sent.Last());
        patch.RootElement.GetProperty("type").GetString().Should().Be("patchState");
        // Missing on the patch path would make the renderer reset the dock on every streaming increment.
        AssertTodoPlan(patch.RootElement.GetProperty("todo"));
    }

    private static void AssertTodoPlan(JsonElement plan)
    {
        var items = plan.GetProperty("items").EnumerateArray().ToArray();
        items.Should().ContainSingle();
        items[0].GetProperty("content").GetString().Should().Be("投影计划");
        items[0].GetProperty("status").GetString().Should().Be("in_progress");
        items[0].GetProperty("activeForm").GetString().Should().Be("投影计划");
    }

    private static SelfClaw.Core.Models.ConversationTurnRecord UsageTurn(DateTimeOffset startedAtUtc, int inputTokens, int outputTokens)
        => new(Guid.NewGuid(), Guid.NewGuid(), SelfClaw.Core.Runtime.AgentExecutionMode.Direct,
            SelfClaw.Core.Runtime.DirectTurnOrigin.Interactive, SelfClaw.Core.Models.ConversationTurnStatus.Succeeded,
            startedAtUtc, startedAtUtc.AddMinutes(1), null,
            new SelfClaw.Core.Models.TurnUsage(InputTokens: inputTokens, OutputTokens: outputTokens,
                ContextTokens: inputTokens + outputTokens, ContextWindowTokens: 32_000,
                LastRequestInputTokens: inputTokens));

    private static void AssertUsage(JsonElement usage, long inputTokens, long outputTokens, int contextTokens)
    {
        usage.GetProperty("inputTokens").GetInt64().Should().Be(inputTokens);
        usage.GetProperty("outputTokens").GetInt64().Should().Be(outputTokens);
        usage.GetProperty("contextTokens").GetInt32().Should().Be(contextTokens);
        usage.GetProperty("contextWindowTokens").GetInt32().Should().Be(32_000);
        usage.GetProperty("contextIsEstimated").GetBoolean().Should().BeFalse();
    }

    private static TranscriptProjectionRequest CreateRequest(string agentName, bool autoScroll)
        => new(
            [],
            [],
            [],
            [],
            [],
            null,
            autoScroll,
            false,
            null,
            "direct",
            "build",
            agentName,
            0,
            "requireApproval");

    private static long ReadRevision(string message)
    {
        using var payload = JsonDocument.Parse(message);
        return payload.RootElement.GetProperty("revision").GetInt64();
    }
}
