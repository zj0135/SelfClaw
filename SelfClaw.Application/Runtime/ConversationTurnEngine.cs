using Microsoft.Extensions.Logging;
using SelfClaw.Application.AgentActivity;
using SelfClaw.Application.Approvals;
using SelfClaw.Application.Questions;
using SelfClaw.Core.Interfaces;
using SelfClaw.Core.Models;
using SelfClaw.Core.Runtime;
using SelfClaw.Core.Runtime.Agent;

namespace SelfClaw.Application.Runtime;

public sealed class ConversationTurnEngine
{
    private readonly IConversationTurnRepository _turns;
    private readonly DesktopTurnFinalizer _turnFinalizer;
    private readonly ConversationTurnRecorder _turnRecorder;
    private readonly IAgentChatRuntime _agentChatRuntime;
    private readonly ConversationSessionCoordinator _sessions;
    private readonly ConversationRunCoordinator _runs;
    private readonly AgentActivityCoordinator _activity;
    private readonly ToolApprovalCoordinator _approval;
    private readonly UserQuestionCoordinator _userQuestions;
    private readonly IConversationCompletionNotifier _completionNotifier;
    private readonly IConversationTitleStarter _titleStarter;
    private readonly ILogger<ConversationTurnEngine> _logger;

    public ConversationTurnEngine(IConversationTurnRepository turns, DesktopTurnFinalizer turnFinalizer,
        ConversationTurnRecorder turnRecorder, IAgentChatRuntime agentChatRuntime, ConversationSessionCoordinator sessions,
        ConversationRunCoordinator runs, AgentActivityCoordinator activity, ToolApprovalCoordinator approval,
        UserQuestionCoordinator userQuestions, IConversationCompletionNotifier completionNotifier,
        IConversationTitleStarter titleStarter, ILogger<ConversationTurnEngine> logger)
    {
        ArgumentNullException.ThrowIfNull(turns);
        ArgumentNullException.ThrowIfNull(turnFinalizer);
        ArgumentNullException.ThrowIfNull(turnRecorder);
        ArgumentNullException.ThrowIfNull(agentChatRuntime);
        ArgumentNullException.ThrowIfNull(sessions);
        ArgumentNullException.ThrowIfNull(runs);
        ArgumentNullException.ThrowIfNull(activity);
        ArgumentNullException.ThrowIfNull(approval);
        ArgumentNullException.ThrowIfNull(userQuestions);
        ArgumentNullException.ThrowIfNull(completionNotifier);
        ArgumentNullException.ThrowIfNull(titleStarter);
        ArgumentNullException.ThrowIfNull(logger);
        _turns = turns;
        _turnFinalizer = turnFinalizer;
        _turnRecorder = turnRecorder;
        _agentChatRuntime = agentChatRuntime;
        _sessions = sessions;
        _runs = runs;
        _activity = activity;
        _approval = approval;
        _userQuestions = userQuestions;
        _completionNotifier = completionNotifier;
        _titleStarter = titleStarter;
        _logger = logger;
    }

    public async Task<ConversationTurnExecutionResult> ExecuteAsync(ConversationRunHandle handle, DesktopConversationTurnRequest request)
    {
        ArgumentNullException.ThrowIfNull(handle);
        ArgumentNullException.ThrowIfNull(request);
        _runs.BeginExecution(handle);
        ConversationRuntimeState? state = null;
        AgentTurnState? turn = null;
        var activityStarted = false;
        string? error = null;
        try
        {
            ValidateRequest(handle, request);
            var conversation = CreateConversation(handle.ConversationId, request);
            state = await _sessions.PrepareRuntimeStateAsync(conversation, false, handle.CancellationToken).ConfigureAwait(false);
            // A first user message means the loaded history is empty; the start commit below only carries the
            // new message, so this check has to happen before the message is merged into the state.
            var isFirstUserMessage = state.Messages.Count == 0;
            var userMessageId = request.InputClaim?.MessageId ?? Guid.NewGuid();
            var started = await _turns.StartTurnAsync(new(conversation,
                new(handle.TurnId, conversation.Id, handle.Mode, handle.Origin, ConversationTurnStatus.Running, DateTimeOffset.UtcNow),
                request.Prompt, userMessageId, BindAttachments(request.Attachments, userMessageId),
                InputClaim: request.InputClaim), handle.CancellationToken).ConfigureAwait(false);
            turn = new AgentTurnState(started.Turn, request.Agent, handle.InputSession);
            state.ReplaceTurn(started.Turn);
            foreach (var message in started.Messages) state.ReplaceMessage(message);
            _runs.AttachState(handle, state);
            _turnRecorder.BeginTurn(state, turn);
            BeginActivity(conversation, request.Agent, turn);
            activityStarted = true;
            if (isFirstUserMessage && handle.Mode == AgentExecutionMode.Direct)
                _titleStarter.TryStart(new ConversationTitleStart(conversation.Id, conversation.Title, request.Prompt, request.ModelProfileId));
            var chatRequest = BuildChatTurnRequest(handle, state, request);
            await StreamTurnAsync(handle, state, turn, chatRequest).ConfigureAwait(false);
            if (!turn.Completed && turn.PendingFinalization is null)
                await FinalizeInterruptedAsync(state, turn, TurnFinalizationKind.Failed, AgentActivityOutcome.Failed,
                    "Agent stream ended before the turn reached a terminal state.").ConfigureAwait(false);
            if (turn.Completed)
                _completionNotifier.Notify(conversation, state.Turns.Single(item => item.Id == turn.TurnId), state.Messages);
        }
        catch (OperationCanceledException)
        {
            handle.InputSession?.Cancel(handle.CancellationToken);
            await HoldUnconsumedSteersAsync(handle, ConversationInputReason.TurnCancelled).ConfigureAwait(false);
            if (state is not null && turn is not null && !turn.Completed && turn.PendingFinalization is null)
                await FinalizeInterruptedAsync(state, turn, TurnFinalizationKind.Cancelled, AgentActivityOutcome.Cancelled, "Generation stopped.").ConfigureAwait(false);
            throw;
        }
        catch (Exception exception)
        {
            error = exception.Message;
            handle.InputSession?.Fail(exception);
            _logger.LogError(exception, "Chat turn failed. RunId={RunId}", handle.RunId);
            await HoldUnconsumedSteersAsync(handle, ConversationInputReason.TurnFailed).ConfigureAwait(false);
            if (state is not null && turn is not null && !turn.Completed && turn.PendingFinalization is null)
                await FinalizeInterruptedAsync(state, turn, TurnFinalizationKind.Failed, AgentActivityOutcome.Failed, exception.Message).ConfigureAwait(false);
        }
        finally
        {
            handle.SetExecutionResult(new(state?.Turns.SingleOrDefault(item => item.Id == handle.TurnId), turn?.Completed == true, error));
            try
            {
                handle.InputSession?.Close();
                if (activityStarted && turn is not null && !turn.Completed)
                    _activity.CompleteInterrupted(turn.TurnId, AgentActivityOutcome.Failed, "The turn could not be finalized.");
            }
            // Queued runs retain admission until the dispatcher has durably applied the outcome.
            finally { if (request.InputClaim is null) _runs.Complete(handle); }
        }
        return handle.ExecutionResult ?? throw new InvalidOperationException("The execution result was not recorded.");
    }

    private async Task StreamTurnAsync(ConversationRunHandle handle, ConversationRuntimeState state,
        AgentTurnState turn, ChatTurnRequest request)
    {
        handle.CancellationToken.ThrowIfCancellationRequested();
        await using var enumerator = _agentChatRuntime.StreamTurnAsync(request, handle.CancellationToken).GetAsyncEnumerator(handle.CancellationToken);
        try
        {
            while (await enumerator.MoveNextAsync().ConfigureAwait(false))
            {
                var update = enumerator.Current;
                await _turnRecorder.ApplyEventAsync(state, turn, update, _turnFinalizer, handle.CancellationToken).ConfigureAwait(false);
                _activity.ApplyEvent(turn.TurnId, update);
            }
        }
        catch (OperationCanceledException)
        {
            handle.InputSession?.Cancel(handle.CancellationToken);
            throw;
        }
        catch (Exception exception)
        {
            handle.InputSession?.Fail(exception);
            throw;
        }
        finally
        {
            // End the ACK waiter before disposing a producer that may itself be waiting for it.
            handle.InputSession?.Close();
        }
    }

    private async Task HoldUnconsumedSteersAsync(ConversationRunHandle handle, string reasonCode)
    {
        if (handle.InputSession is not { } session) return;
        try
        {
            await session.HoldUnconsumedSteersAsync(reasonCode).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            // The turn's real failure must not be masked by a settlement failure; startup recovery holds leftovers.
            _logger.LogError(exception, "Failed to hold unconsumed steer inputs for turn {TurnId}.", handle.TurnId);
        }
    }

    private async Task FinalizeInterruptedAsync(ConversationRuntimeState state, AgentTurnState turn,
        TurnFinalizationKind kind, AgentActivityOutcome outcome, string message)
    {
        await _turnRecorder.FinalizeInterruptedAsync(state, turn, kind, message, _turnFinalizer).ConfigureAwait(false);
        _activity.CompleteInterrupted(turn.TurnId, outcome, message);
    }

    private ChatTurnRequest BuildChatTurnRequest(ConversationRunHandle handle,
        ConversationRuntimeState state, DesktopConversationTurnRequest request)
    {
        if (handle.Mode != AgentExecutionMode.Direct)
        {
            throw new InvalidOperationException($"Execution mode '{handle.Mode}' is not supported.");
        }

        var snapshot = state.CaptureSnapshot();
        return new DirectChatTurnRequest(handle.TurnId, handle.ConversationId, request.WorkspaceRoot, request.Agent,
            snapshot.Messages, snapshot.Turns, request.ModelProfileId, request.ToolPermissionMode, _approval,
            new(DirectTurnOrigin.Interactive, null, null), snapshot.ToolRuns, InputSession: handle.InputSession,
            Steering: handle.InputSession, Compression: ConversationCompactionSelector.SelectLatest(snapshot.Compactions),
            UserQuestionHandler: _userQuestions);
    }

    private void BeginActivity(ConversationRecord conversation, AgentRuntimeDefinition agent, AgentTurnState turn)
        => _activity.BeginTurn(new AgentActivityContext(turn.TurnId, conversation.Id, conversation.Title,
            agent.Id, agent.Name, agent.Mode, turn.StartedAtUtc));

    private static void ValidateRequest(ConversationRunHandle handle, DesktopConversationTurnRequest request)
    {
        if (handle.Origin != DirectTurnOrigin.Interactive || request.Agent.Mode != handle.Mode ||
            (request.Conversation is { } conversation && (conversation.Id != handle.ConversationId || conversation.Kind != ConversationKind.Interactive)) ||
            (request.ConversationId is Guid id && id != handle.ConversationId))
            throw new InvalidOperationException("The submitted turn does not match its run reservation.");
        handle.CancellationToken.ThrowIfCancellationRequested();
    }

    private static ConversationRecord CreateConversation(Guid conversationId, DesktopConversationTurnRequest request)
    {
        var now = DateTimeOffset.UtcNow;
        var conversation = request.Conversation ?? new ConversationRecord(conversationId, "New chat", request.WorkspaceRoot?.Id,
            ConversationMode.Programming, request.ToolPermissionMode, request.Agent.Id, now, now);
        var title = request.Prompt.ReplaceLineEndings(" ").Trim();
        return conversation with
        {
            Title = conversation.Title == "New chat" ? (title.Length > 48 ? title[..48] + "..." : title) : conversation.Title,
            WorkspaceRootId = request.WorkspaceRoot?.Id,
            Mode = ConversationMode.Programming,
            ToolPermissionMode = request.ToolPermissionMode,
            UpdatedAtUtc = now
        };
    }

    // The start writer refuses an attachment that names another message, and the user message
    // identity is only decided here, so the records are rebound before the start is written.
    private static IReadOnlyList<MessageAttachmentRecord>? BindAttachments(
        IReadOnlyList<MessageAttachmentRecord>? attachments, Guid messageId)
        => attachments is { Count: > 0 }
            ? attachments.Select(attachment => attachment with { MessageId = messageId }).ToArray()
            : null;
}
