using Microsoft.Extensions.AI;
using SelfClaw.AgentContracts.Context.Dtos;
using SelfClaw.AgentContracts.Runtime.Dtos;
using SelfClaw.AgentCore.Runtime.Implementations;

namespace SelfClaw.AgentCore.Context.Implementations;

internal sealed class AgentConversationContext
{
    private readonly List<AgentContextUnit> _units;
    private AgentContextSummary? _summary;
    private long _nextSequence;
    private long _revision;
    private List<AgentStoredContribution> _contributions;

    internal AgentConversationContext(List<AgentContextUnit> units, AgentContextSummary? summary, long revision,
        IEnumerable<AgentStoredContribution>? contributions = null)
    {
        _units = units;
        _summary = summary;
        _revision = revision;
        _contributions = (contributions ?? []).Select(AgentSnapshot.Contribution).ToList();
        _nextSequence = checked(Math.Max(units.LastOrDefault()?.Sequence ?? 0,
            summary?.Coverage.LastOrDefault()?.LastSequence ?? 0) + 1);
    }

    internal long Revision => _revision;
    internal AgentContextSummary? Summary => AgentSnapshot.Summary(_summary);
    internal IReadOnlyList<AgentContextUnit> Units => _units.Select(AgentSnapshot.Unit).ToArray();
    internal IReadOnlyList<AgentStoredContribution> Contributions => _contributions.Select(AgentSnapshot.Contribution).ToArray();

    internal AgentState Snapshot() => new(
        _units.SelectMany(u => u.Messages).Select(AgentSnapshot.Message).ToArray(),
        new AgentContextState(_units.Select(u => new AgentContextSpan(u.Sequence, u.Messages.Count, u.Retention)).ToArray(),
            Summary, _revision), Contributions);

    internal AgentConversationContext Fork() => new(_units.Select(AgentSnapshot.Unit).ToList(), Summary, _revision, Contributions);

    internal void ReplaceFrom(AgentConversationContext candidate, long revision)
    {
        if (_revision != revision)
            throw new InvalidOperationException("Context changed before the input could be applied.");
        var units = candidate.Units.ToList();
        var summary = candidate.Summary;
        var contributions = candidate.Contributions.ToList();
        _units.Clear();
        _units.AddRange(units);
        _summary = summary;
        _contributions = contributions;
        _nextSequence = candidate._nextSequence;
        _revision = candidate._revision;
    }

    internal void ReplaceContributions(IReadOnlyList<AgentStoredContribution> contributions)
    {
        var captured = contributions.Select(AgentSnapshot.Contribution).ToList();
        var next = checked(_revision + 1);
        _contributions = captured;
        _revision = next;
    }

    internal void AppendInputs(IEnumerable<ChatMessage> messages)
    {
        foreach (var message in messages)
        {
            var next = checked(_nextSequence + 1);
            var revision = checked(_revision + 1);
            _units.Add(new(_nextSequence, [AgentSnapshot.Message(message)], AgentContextRetention.CurrentRun));
            _nextSequence = next;
            _revision = revision;
        }
    }

    internal void ExpireRequestContributions()
    {
        if (_contributions.Any(item => item.Contribution.Scope == AgentContributionScope.Request))
            ReplaceContributions(_contributions.Where(item => item.Contribution.Scope != AgentContributionScope.Request).ToArray());
    }

    internal IReadOnlyList<AgentContextUnit> Candidates(int keepRecentUnits)
    {
        // Results from the latest tool request must reach the main model before they can be summarized.
        var latestResponse = _units.LastOrDefault(unit => unit.Messages.Any(message => message.Role == ChatRole.Assistant));
        var awaitingInterpretation = latestResponse?.Messages.SelectMany(message => message.Contents)
            .OfType<FunctionCallContent>().Any(call => !call.InformationalOnly) == true ? latestResponse.Sequence : (long?)null;
        return _units.Take(Math.Max(0, _units.Count - keepRecentUnits))
            .Where(unit => unit.Retention == AgentContextRetention.Compressible && unit.Sequence != awaitingInterpretation)
            .Select(AgentSnapshot.Unit).ToArray();
    }

    internal bool Apply(long revision, IReadOnlyList<AgentContextUnit> candidates, AgentContextSummary summary)
    {
        if (revision != _revision)
            return false;
        var removed = candidates.Select(u => u.Sequence).ToHashSet();
        var captured = AgentSnapshot.Summary(summary);
        var nextRevision = checked(_revision + 1);
        _units.RemoveAll(u => removed.Contains(u.Sequence));
        _summary = captured;
        _revision = nextRevision;
        return true;
    }

    internal void AppendResponse(IEnumerable<ChatMessage> messages)
    {
        var nextSequence = checked(_nextSequence + 1);
        var nextRevision = checked(_revision + 1);
        var unit = new AgentContextUnit(_nextSequence, messages.Select(AgentSnapshot.Message).ToArray(), AgentContextRetention.Compressible);
        _units.Add(unit);
        _nextSequence = nextSequence;
        _revision = nextRevision;
    }

    internal void AppendToolResult(ChatMessage message)
    {
        var unit = _units[^1];
        var nextRevision = checked(_revision + 1);
        _units[^1] = unit with { Messages = unit.Messages.Append(AgentSnapshot.Message(message)).ToArray() };
        _revision = nextRevision;
    }

}
