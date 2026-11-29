using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.Extensions.AI;
using SelfClaw.AgentContracts.Context.Dtos;
using SelfClaw.AgentContracts.Events.Dtos;
using SelfClaw.AgentContracts.Inputs.Dtos;
using SelfClaw.AgentContracts.Runtime.Dtos;
using SelfClaw.AgentContracts.Tools.Dtos;
using SelfClaw.AgentCore.Context.Implementations;
using SelfClaw.AgentCore.Errors;
using SelfClaw.AgentCore.Inputs.Implementations;
using SelfClaw.AgentCore.Tools.Implementations;

namespace SelfClaw.AgentCore.Runtime.Implementations;

internal sealed class AgentExecution
{
    private readonly Guid _runId;
    private readonly IChatClient _client;
    private readonly ChatOptions _options;
    private readonly AgentLimits _limits;
    private readonly AgentToolExecutor _toolExecutor;
    private readonly ChannelWriter<AgentEvent> _events;
    private readonly AgentConversationContext _context;
    private readonly AgentContextPreparation _preparation;
    private readonly AgentContributionManager _contributions;
    private readonly AgentInputSession _inputs;
    private readonly AgentInputProcessor _inputProcessor;
    private readonly HashSet<string> _seen;
    private readonly Queue<FunctionCallContent> _pending = new();
    private readonly AgentProgressGuard _progress = new();
    private UsageDetails? _usage;
    private int _requests;
    private int _toolCalls;
    private int _faults;
    private AgentStopReason? _reason;
    private string? _error;

    internal AgentExecution(Guid runId, IChatClient client, ChatOptions options,
        IReadOnlyDictionary<string, AgentTool> tools, AgentLimits limits, AgentServices services,
        AgentContextPolicy contextPolicy, AgentConversationContext context, IReadOnlyList<AgentContextSource> sources,
        AgentInputSession inputs, HashSet<string> seen, ChannelWriter<AgentEvent> events)
    {
        _runId = runId;
        _client = client;
        _options = options;
        _options.Tools = tools.Values.Select(t => (AITool)t.Function).ToList();
        _limits = limits;
        _inputs = inputs;
        _toolExecutor = new AgentToolExecutor(tools, services, inputs);
        _context = context;
        _preparation = new AgentContextPreparation(runId, context, contextPolicy, options, services, events);
        _contributions = new AgentContributionManager(runId, sources, context, contextPolicy.MaxContributions, events);
        _inputProcessor = new AgentInputProcessor(runId, inputs, context, _preparation, services.InputCommitter, events);
        _seen = seen;
        _events = events;
    }

    internal async Task<AgentResult> ExecuteAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _contributions.UpdateAsync(AgentContextBoundary.RunStarting, _requests, cancellationToken).ConfigureAwait(false);
            await ExecuteLoopAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _reason = AgentStopReason.Cancelled;
        }
        catch (AgentExecutionException exception)
        {
            _reason = exception.Reason;
            _error = exception.Message;
        }
        catch (Exception exception)
        {
            _reason = AgentStopReason.InternalFailure;
            _error = exception.Message;
        }
        await SettleAsync(cancellationToken).ConfigureAwait(false);
        return Result();
    }

    internal AgentResult Result()
    {
        var reason = _reason ?? AgentStopReason.Cancelled;
        var status = reason switch
        {
            AgentStopReason.Completed => AgentRunStatus.Completed,
            AgentStopReason.Cancelled => AgentRunStatus.Cancelled,
            AgentStopReason.RequestLimit or AgentStopReason.ToolLimit or AgentStopReason.ToolFailures
                or AgentStopReason.NoProgress or AgentStopReason.OutputLimit
                or AgentStopReason.ContextWindowExceeded => AgentRunStatus.LimitReached,
            _ => AgentRunStatus.Failed
        };
        return new(status, reason, _context.Snapshot(), _requests, _toolCalls, AgentSnapshot.Usage(_usage), _error,
            _preparation.Attempts, _preparation.Usage, _inputs.Outcomes());
    }

    private async Task ExecuteLoopAsync(CancellationToken cancellationToken)
    {
        while (_reason is null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await ConsumeInputsAsync(false, cancellationToken).ConfigureAwait(false);
            if (_reason is not null) break;
            await RequestModelAsync(cancellationToken).ConfigureAwait(false);
            if (_reason is null)
            {
                await ExecuteBatchAsync(cancellationToken).ConfigureAwait(false);
                if (_reason is null)
                    await _contributions.UpdateAsync(AgentContextBoundary.AfterToolBatch, _requests, cancellationToken).ConfigureAwait(false);
            }
            else if (_reason == AgentStopReason.Completed)
            {
                _reason = null;
                if (!await ConsumeInputsAsync(true, cancellationToken).ConfigureAwait(false) && _reason is null)
                    _reason = AgentStopReason.Completed;
            }
        }
    }

    private async Task SettleAsync(CancellationToken cancellationToken)
    {
        _inputs.CloseIntake();
        await ClosePendingAsync(cancellationToken).ConfigureAwait(false);
        var outcomes = _inputs.Close(_reason == AgentStopReason.Cancelled ? AgentInputReason.Cancelled
            : _reason == AgentStopReason.RequestLimit ? AgentInputReason.RequestBudgetExceeded
            : _reason == AgentStopReason.Completed ? AgentInputReason.Closed : AgentInputReason.RunFailed);
        if (!cancellationToken.IsCancellationRequested)
        {
            try { await _inputProcessor.PublishAsync(outcomes, cancellationToken).ConfigureAwait(false); }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { _reason = AgentStopReason.Cancelled; }
        }
    }

    private async Task RequestModelAsync(CancellationToken cancellationToken)
    {
        if (_requests >= _limits.MaxModelRequests)
        {
            _reason = AgentStopReason.RequestLimit;
            return;
        }
        IReadOnlyList<ChatMessage>? messages;
        try
        {
            messages = await PrepareModelContextAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (AgentExecutionException) { throw; }
        catch (Exception exception) { throw new AgentExecutionException(AgentStopReason.ContextPreparationFailure, exception); }
        if (messages is null) return;
        cancellationToken.ThrowIfCancellationRequested();
        _requests++;
        ChatResponse response;
        try
        {
            response = await StreamModelAsync(messages, cancellationToken).ToChatResponseAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception exception)
        {
            throw new AgentExecutionException(AgentStopReason.ModelFailure, exception);
        }
        AcceptResponse(response);
        _context.ExpireRequestContributions();
    }

    private async ValueTask<IReadOnlyList<ChatMessage>?> PrepareModelContextAsync(CancellationToken cancellationToken)
    {
        while (_reason is null)
        {
            await _contributions.UpdateAsync(AgentContextBoundary.BeforeModelRequest, _requests, cancellationToken).ConfigureAwait(false);
            var messages = await _preparation.PrepareAsync(cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            // Preparation may await retrieval or compaction; inputs accepted meanwhile precede the request permit.
            if (_inputs.TryPassInputBoundary()) return messages;
            await ConsumeInputsAsync(false, cancellationToken).ConfigureAwait(false);
        }
        return null;
    }

    private void AcceptResponse(ChatResponse response)
    {
        if (response.Usage is not null)
        {
            _usage ??= new UsageDetails();
            _usage.Add(response.Usage);
        }
        _reason = AgentValidation.Response(response, _seen);
        if (_reason is not null)
            return;
        var messages = response.Messages.Select(AgentSnapshot.Message).ToArray();
        _context.AppendResponse(messages);
        foreach (var call in messages.SelectMany(m => m.Contents).OfType<FunctionCallContent>().Where(c => !c.InformationalOnly))
        {
            _seen.Add(call.CallId);
            _pending.Enqueue(call);
        }
        if (_pending.Count == 0)
            _reason = AgentStopReason.Completed;
        else if (_requests >= _limits.MaxModelRequests)
            _reason = AgentStopReason.RequestLimit;
    }

    private async IAsyncEnumerable<ChatResponseUpdate> StreamModelAsync(
        IReadOnlyList<ChatMessage> messages,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var update in _client.GetStreamingResponseAsync(messages, _options.Clone(), cancellationToken)
            .WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var captured = AgentSnapshot.Update(update);
            await _events.WriteAsync(new AgentModelUpdate(_runId, _requests, AgentSnapshot.Update(captured)), cancellationToken)
                .ConfigureAwait(false);
            // Drain the full stream: some providers send usage after the finish reason.
            yield return captured;
        }
        cancellationToken.ThrowIfCancellationRequested();
    }

    private async Task ExecuteBatchAsync(CancellationToken cancellationToken)
    {
        var calls = new List<AgentToolCall>();
        var results = new List<AgentToolResult>();
        while (_pending.TryPeek(out var content) && _reason is null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_toolCalls >= _limits.MaxToolCalls)
            {
                _reason = AgentStopReason.ToolLimit;
                break;
            }
            var call = AgentSnapshot.Call(content);
            _toolCalls++;
            await _events.WriteAsync(new AgentToolStarted(_runId, AgentSnapshot.Call(call)), cancellationToken).ConfigureAwait(false);
            var snapshot = new AgentExecutionSnapshot(_runId, _context.Snapshot(), _pending.Select(AgentSnapshot.Call).ToArray());
            var result = await _toolExecutor.InvokeAsync(content, call, snapshot, cancellationToken)
                .ConfigureAwait(false);
            await CompleteToolAsync(call, result, cancellationToken).ConfigureAwait(false);
            calls.Add(call);
            results.Add(result);
            if (result.Reason == AgentToolResultReason.SupersededByInput)
            {
                await ClosePendingAsync(cancellationToken, "A new input superseded the tool batch.",
                    AgentToolResultReason.SupersededByInput).ConfigureAwait(false);
                break;
            }
            _faults = result.Status == AgentToolStatus.Failed ? _faults + 1 : 0;
            if (_faults >= _limits.MaxConsecutiveToolFailures)
                _reason = AgentStopReason.ToolFailures;
            if (result.Control == AgentToolControl.RequireModelDecision)
            {
                await ClosePendingAsync(cancellationToken, "A new model decision is required.",
                    AgentToolResultReason.ModelDecisionRequired).ConfigureAwait(false);
                break;
            }
        }
        if (_reason is null && _inputs.TryPassInputBoundary() && _progress.Repeated(calls, results, _limits.MaxRepeatedToolBatches))
            _reason = AgentStopReason.NoProgress;
    }

    private async ValueTask CompleteToolAsync(AgentToolCall call, AgentToolResult result, CancellationToken cancellationToken)
    {
        var value = result.Status == AgentToolStatus.Succeeded ? AgentSnapshot.Value(result.Value)
            : JsonSerializer.SerializeToElement(new { status = result.Status.ToString(), reason = result.Reason.ToString(),
                error = result.Error, value = result.Value },
                AgentModelDataJson.Options);
        _context.AppendToolResult(new ChatMessage(ChatRole.Tool, [new FunctionResultContent(call.CallId, value)]));
        _pending.Dequeue();
        if (!cancellationToken.IsCancellationRequested)
            await _events.WriteAsync(new AgentToolCompleted(_runId, AgentSnapshot.Call(call), AgentSnapshot.Result(result)), cancellationToken)
                .ConfigureAwait(false);
    }

    private async Task ClosePendingAsync(CancellationToken cancellationToken, string? message = null,
        AgentToolResultReason reason = AgentToolResultReason.RunStopped)
    {
        while (_pending.TryPeek(out var content))
        {
            var result = new AgentToolResult(Status: cancellationToken.IsCancellationRequested
                ? AgentToolStatus.Cancelled : AgentToolStatus.Skipped,
                Error: message ?? $"Run stopped: {_reason}.", Reason: reason);
            try
            {
                await CompleteToolAsync(AgentSnapshot.Call(content), result, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                _reason = AgentStopReason.Cancelled;
            }
        }
    }

    private async ValueTask<bool> ConsumeInputsAsync(bool finalBoundary, CancellationToken cancellationToken)
    {
        var applied = false;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var batch = _inputs.TakeBatch(finalBoundary);
            if (batch is null) return applied;
            if (_requests >= _limits.MaxModelRequests)
            {
                await _inputProcessor.PublishAsync(_inputs.Settle(batch, AgentInputDisposition.NotApplied,
                    AgentInputReason.RequestBudgetExceeded), cancellationToken).ConfigureAwait(false);
                _reason = AgentStopReason.RequestLimit;
                return applied;
            }
            if (!await _inputProcessor.ApplyAsync(batch, cancellationToken).ConfigureAwait(false))
            {
                _reason = finalBoundary ? AgentStopReason.Completed : AgentStopReason.ContextWindowExceeded;
                return applied;
            }
            applied = true;
            _progress.Reset();
            if (finalBoundary) return true;
        }
    }
}
