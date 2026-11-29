using System.Threading.Channels;
using SelfClaw.AgentContracts.Context.Dtos;
using SelfClaw.AgentContracts.Events.Dtos;
using SelfClaw.AgentContracts.Runtime.Dtos;
using SelfClaw.AgentCore.Errors;
using SelfClaw.AgentCore.Runtime.Implementations;

namespace SelfClaw.AgentCore.Context.Implementations;

internal sealed class AgentContributionManager
{
    private readonly Guid _runId;
    private readonly IReadOnlyList<AgentContextSource> _sources;
    private readonly AgentConversationContext _context;
    private readonly int _maximum;
    private readonly ChannelWriter<AgentEvent> _events;

    internal AgentContributionManager(Guid runId, IReadOnlyList<AgentContextSource> sources,
        AgentConversationContext context, int maximum, ChannelWriter<AgentEvent> events)
    {
        _runId = runId;
        _sources = sources;
        _context = context;
        _maximum = maximum;
        _events = events;
    }

    internal async ValueTask UpdateAsync(AgentContextBoundary boundary, int requests, CancellationToken cancellationToken)
    {
        var next = _context.Fork();
        var contributions = next.Contributions.ToList();
        var changed = false;
        try
        {
            foreach (var source in _sources)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var update = await source.Contributor.ContributeAsync(new(_runId, boundary, requests, next.Snapshot()), cancellationToken)
                    .ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                Apply(source, update, contributions);
                AgentContributionRules.ValidateStored(contributions, _sources, _maximum);
                changed |= update.Upserts.Count > 0 || update.RemoveIds?.Count > 0;
                next.ReplaceContributions(contributions);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception exception) { throw new AgentExecutionException(AgentStopReason.ContextPreparationFailure, exception); }
        if (!changed)
            return;
        _context.ReplaceContributions(contributions);
        await _events.WriteAsync(new AgentContextChanged(_runId, boundary, _context.Snapshot()), cancellationToken).ConfigureAwait(false);
    }

    private static void Apply(AgentContextSource source, AgentContextChanges update, List<AgentStoredContribution> contributions)
    {
        ArgumentNullException.ThrowIfNull(update);
        ArgumentNullException.ThrowIfNull(update.Upserts);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in update.RemoveIds ?? [])
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(id);
            if (!ids.Add(id))
                throw new ArgumentException("Duplicate contribution operation.");
            contributions.RemoveAll(item => item.SourceId == source.Id && item.Contribution.Id == id);
        }
        foreach (var contribution in update.Upserts)
        {
            AgentContributionRules.Validate(contribution, source.AllowInstructions);
            if (!ids.Add(contribution.Id))
                throw new ArgumentException("Duplicate contribution operation.");
            var index = contributions.FindIndex(item => item.SourceId == source.Id && item.Contribution.Id == contribution.Id);
            if (index >= 0 && contribution.Update != AgentContributionUpdate.Replace)
                throw new ArgumentException("Existing contributions require explicit replacement.");
            var captured = AgentSnapshot.Contribution(new(source.Id, contribution));
            if (index < 0) contributions.Add(captured);
            else contributions[index] = captured;
        }
    }
}
