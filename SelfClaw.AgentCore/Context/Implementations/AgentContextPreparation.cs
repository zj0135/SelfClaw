using System.Threading.Channels;
using Microsoft.Extensions.AI;
using SelfClaw.AgentContracts.Context.Abstractions;
using SelfClaw.AgentContracts.Context.Dtos;
using SelfClaw.AgentContracts.Events.Dtos;
using SelfClaw.AgentContracts.Runtime.Dtos;
using SelfClaw.AgentCore.Context.Dtos;
using SelfClaw.AgentCore.Errors;
using SelfClaw.AgentCore.Runtime.Implementations;

namespace SelfClaw.AgentCore.Context.Implementations;

internal sealed class AgentContextPreparation
{
    private readonly Guid _runId;
    private readonly AgentConversationContext _context;
    private readonly AgentContextPolicy _policy;
    private readonly ChatOptions _options;
    private readonly int _reserve;
    private readonly AgentContextMeter _meter;
    private readonly IAgentContextCompressor? _compressor;
    private readonly ChannelWriter<AgentEvent> _events;
    private readonly IAgentCompactionPlanner _planner;
    private readonly AgentRequestProjection _projection;
    private int _attempts;
    private UsageDetails? _usage;

    internal AgentContextPreparation(Guid runId, AgentConversationContext context, AgentContextPolicy policy,
        ChatOptions options, AgentServices services, ChannelWriter<AgentEvent> events)
    {
        _runId = runId;
        _context = context;
        _policy = policy;
        _options = options;
        _reserve = AgentContextRules.ValidatePolicy(policy, options);
        _meter = new AgentContextMeter(services.TokenCounter);
        _compressor = services.ContextCompressor;
        _events = events;
        _planner = services.CompactionPlanner ?? new DefaultCompactionPlanner();
        _projection = new AgentRequestProjection(services.ContextProjector);
    }

    internal int Attempts => _attempts;
    internal UsageDetails? Usage => AgentSnapshot.Usage(_usage);

    internal async ValueTask<IReadOnlyList<ChatMessage>> PrepareAsync(CancellationToken cancellationToken)
    {
        var messages = await _projection.ComposeAsync(_context, cancellationToken).ConfigureAwait(false);
        var count = await _meter.CountAsync(messages, _options, cancellationToken).ConfigureAwait(false);
        if (_policy.ContextWindowTokens.HasValue || count.InputTokens.HasValue)
            await _events.WriteAsync(new AgentContextMeasured(_runId, _context.Revision, count, _reserve,
                _policy.ContextWindowTokens), cancellationToken).ConfigureAwait(false);
        if (_compressor is not null && _attempts < _policy.MaxCompactionAttempts)
        {
            var plan = await PlanAsync(count, cancellationToken).ConfigureAwait(false);
            if (plan is not null)
            {
                var candidates = _context.Units.Where(unit => plan.Sequences.Contains(unit.Sequence)).ToArray();
                var revised = await CompactAsync(candidates, plan.MaxSummaryTokens, count, cancellationToken).ConfigureAwait(false);
                if (revised is not null)
                {
                    messages = revised.Messages;
                    count = revised.Count;
                }
            }
        }
        AgentContextMeter.EnsureFits(count, _policy, _reserve);
        return messages;
    }

    internal async ValueTask CheckCandidateAsync(AgentConversationContext candidate, CancellationToken cancellationToken)
    {
        try
        {
            var messages = await _projection.ComposeAsync(candidate, cancellationToken).ConfigureAwait(false);
            var count = await _meter.CountAsync(messages, _options, cancellationToken).ConfigureAwait(false);
            AgentContextMeter.EnsureFits(count, _policy, _reserve);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (AgentExecutionException) { throw; }
        catch (Exception exception) { throw new AgentExecutionException(AgentStopReason.ContextPreparationFailure, exception); }
    }

    private async ValueTask<AgentCompactionPlan?> PlanAsync(AgentTokenCount count, CancellationToken cancellationToken)
    {
        var eligible = _context.Candidates(0).Select(unit => unit.Sequence).ToArray();
        var revision = _context.Revision;
        var plan = await _planner.PlanAsync(new(revision, _context.Units, eligible.ToArray(), _context.Summary,
            count, _policy, _reserve), cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (plan is null)
            return null;
        ArgumentNullException.ThrowIfNull(plan.Sequences);
        var sequences = plan.Sequences.ToArray();
        if (plan.Revision != revision || plan.MaxSummaryTokens < 1 || plan.MaxSummaryTokens > _policy.MaxSummaryTokens
            || sequences.Length == 0 || sequences.Distinct().Count() != sequences.Length
            || !sequences.SequenceEqual(sequences.Order()) || sequences.Any(sequence => !eligible.Contains(sequence)))
            throw new ArgumentException("Compaction plan is stale or selects invalid/protected units or output budget.");
        return plan with { Sequences = sequences };
    }

    private async ValueTask<AgentPreparedContext?> CompactAsync(IReadOnlyList<AgentContextUnit> candidates, int summaryTokens,
        AgentTokenCount before, CancellationToken cancellationToken)
    {
        if (_compressor is null)
            return null;
        var revision = _context.Revision;
        var coverage = AgentContextRules.MergeCoverage(_context.Summary, candidates);
        _attempts++;
        await _events.WriteAsync(new AgentCompactionStarted(_runId, _attempts, revision, coverage.ToArray()), cancellationToken)
            .ConfigureAwait(false);
        AgentCompactionResult result;
        try
        {
            var request = new AgentCompactionRequest(_context.Summary, candidates.Select(AgentSnapshot.Unit).ToArray(),
                summaryTokens);
            result = await _compressor.CompressAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception exception)
        {
            await FailAsync(AgentCompactionFailure.ServiceFailure, exception.Message, cancellationToken).ConfigureAwait(false);
            return null;
        }
        if (result?.Usage is { } usage)
        {
            _usage ??= new UsageDetails();
            _usage.Add(usage);
        }
        cancellationToken.ThrowIfCancellationRequested();
        if (result is null || result.Error is not null || string.IsNullOrWhiteSpace(result.Summary))
        {
            await FailAsync(result?.Error is null ? AgentCompactionFailure.InvalidSummary : AgentCompactionFailure.ServiceFailure,
                result?.Error, cancellationToken).ConfigureAwait(false);
            return null;
        }
        var summary = new AgentContextSummary(result.Summary, coverage);
        return await ValidateAndApplyAsync(revision, candidates, summary, before, cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask<AgentPreparedContext?> ValidateAndApplyAsync(long revision, IReadOnlyList<AgentContextUnit> candidates,
        AgentContextSummary summary, AgentTokenCount before, CancellationToken cancellationToken)
    {
        AgentTokenCount count;
        IReadOnlyList<ChatMessage> messages;
        try
        {
            var candidate = _context.Fork();
            if (!candidate.Apply(revision, candidates, summary))
                throw new InvalidOperationException("Stale compaction candidate.");
            messages = await _projection.ComposeAsync(candidate, cancellationToken).ConfigureAwait(false);
            count = await _meter.CountAsync(messages, _options, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception exception)
        {
            await FailAsync(AgentCompactionFailure.CountFailure, exception.Message, cancellationToken).ConfigureAwait(false);
            return null;
        }
        var failure = CandidateFailure(count, before);
        if (failure is not null)
        {
            await FailAsync(failure.Value, null, cancellationToken).ConfigureAwait(false);
            return null;
        }
        cancellationToken.ThrowIfCancellationRequested();
        if (!_context.Apply(revision, candidates, summary))
        {
            await FailAsync(AgentCompactionFailure.StaleContext, null, cancellationToken).ConfigureAwait(false);
            return null;
        }
        await _events.WriteAsync(new AgentCompactionCompleted(_runId, _attempts,
            summary with { Coverage = summary.Coverage.ToArray() }, before, count, _context.Snapshot()), cancellationToken)
            .ConfigureAwait(false);
        return new(messages, count);
    }

    private AgentCompactionFailure? CandidateFailure(AgentTokenCount count, AgentTokenCount before)
    {
        if (count.InputTokens is not long tokens)
            return AgentCompactionFailure.CountUnavailable;
        if (_policy.ContextWindowTokens is int window && tokens > (long)window - _reserve)
            return AgentCompactionFailure.CandidateTooLarge;
        return before.InputTokens is null ? AgentCompactionFailure.CountUnavailable
            : tokens >= before.InputTokens ? AgentCompactionFailure.NoReduction : null;
    }

    private ValueTask FailAsync(AgentCompactionFailure failure, string? error, CancellationToken cancellationToken) =>
        _events.WriteAsync(new AgentCompactionFailed(_runId, _attempts, failure, error), cancellationToken);
}
