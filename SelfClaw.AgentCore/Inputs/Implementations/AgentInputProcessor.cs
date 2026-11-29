using System.Threading.Channels;
using SelfClaw.AgentContracts.Events.Dtos;
using SelfClaw.AgentContracts.Inputs.Abstractions;
using SelfClaw.AgentContracts.Inputs.Dtos;
using SelfClaw.AgentContracts.Runtime.Dtos;
using SelfClaw.AgentCore.Context.Implementations;
using SelfClaw.AgentCore.Errors;
using SelfClaw.AgentCore.Inputs.Dtos;
using SelfClaw.AgentCore.Runtime.Implementations;

namespace SelfClaw.AgentCore.Inputs.Implementations;

internal sealed class AgentInputProcessor
{
    private readonly Guid _runId;
    private readonly AgentInputSession _inputs;
    private readonly AgentConversationContext _context;
    private readonly AgentContextPreparation _preparation;
    private readonly IAgentInputCommitter? _committer;
    private readonly ChannelWriter<AgentEvent> _events;

    internal AgentInputProcessor(Guid runId, AgentInputSession inputs, AgentConversationContext context,
        AgentContextPreparation preparation, IAgentInputCommitter? committer, ChannelWriter<AgentEvent> events)
    {
        _runId = runId;
        _inputs = inputs;
        _context = context;
        _preparation = preparation;
        _committer = committer;
        _events = events;
    }

    internal async ValueTask<bool> ApplyAsync(AgentInputBatch batch, CancellationToken cancellationToken)
    {
        var revision = _context.Revision;
        var candidate = _context.Fork();
        candidate.AppendInputs(batch.Inputs.SelectMany(input => input.Messages));
        try { await _preparation.CheckCandidateAsync(candidate, cancellationToken).ConfigureAwait(false); }
        catch (AgentExecutionException exception) when (exception.Reason is AgentStopReason.ContextWindowExceeded
            or AgentStopReason.ContextCountUnavailable)
        {
            await PublishAsync(_inputs.Settle(batch, AgentInputDisposition.NotApplied, AgentInputReason.ContextBudgetExceeded),
                cancellationToken).ConfigureAwait(false);
            return false;
        }
        cancellationToken.ThrowIfCancellationRequested();
        var result = await CommitAsync(batch, revision, candidate, cancellationToken).ConfigureAwait(false);
        if (result.Status == AgentInputCommitStatus.Committed)
        {
            _context.ReplaceFrom(candidate, revision);
            var outcomes = _inputs.Settle(batch, AgentInputDisposition.Applied);
            if (!cancellationToken.IsCancellationRequested)
                await PublishAsync(outcomes, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            return true;
        }
        var uncertain = result.Status != AgentInputCommitStatus.NotCommitted;
        var settled = _inputs.Settle(batch, uncertain ? AgentInputDisposition.CommitUncertain : AgentInputDisposition.NotApplied,
            uncertain ? AgentInputReason.CommitUncertain : AgentInputReason.CommitFailed, result.Error);
        if (!cancellationToken.IsCancellationRequested) await PublishAsync(settled, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        throw new AgentExecutionException(uncertain ? AgentStopReason.InputCommitUncertain : AgentStopReason.InputCommitFailure,
            new InvalidOperationException(result.Error ?? "The input boundary was not committed."));
    }

    internal async ValueTask PublishAsync(IReadOnlyList<AgentInputOutcome> outcomes, CancellationToken cancellationToken)
    {
        foreach (var outcome in outcomes)
            await _events.WriteAsync(new AgentInputProcessed(_runId, outcome), cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask<AgentInputCommitResult> CommitAsync(AgentInputBatch batch, long revision,
        AgentConversationContext candidate, CancellationToken cancellationToken)
    {
        if (_committer is null) return new(AgentInputCommitStatus.Committed);
        try
        {
            var inputs = batch.Inputs.Select(input => input with
            { Messages = input.Messages.Select(AgentSnapshot.Message).ToArray() }).ToArray();
            var result = await _committer.CommitAsync(new(batch.BoundaryId, _runId, revision, inputs, candidate.Snapshot()),
                cancellationToken).ConfigureAwait(false);
            return result is not null && Enum.IsDefined(result.Status) ? result
                : new(AgentInputCommitStatus.Uncertain, "The input committer returned an invalid result.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _inputs.Settle(batch, AgentInputDisposition.CommitUncertain, AgentInputReason.CommitUncertain,
                "Cancellation interrupted confirmation of the host commit.");
            throw;
        }
        catch (Exception exception) { return new(AgentInputCommitStatus.Uncertain, exception.Message); }
    }
}
