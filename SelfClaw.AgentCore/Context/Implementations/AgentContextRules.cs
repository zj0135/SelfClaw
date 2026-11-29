using Microsoft.Extensions.AI;
using SelfClaw.AgentContracts.Context.Dtos;

namespace SelfClaw.AgentCore.Context.Implementations;

internal static class AgentContextRules
{
    internal static int ValidatePolicy(AgentContextPolicy policy, ChatOptions options)
    {
        if (policy.ContextWindowTokens is int window)
            ArgumentOutOfRangeException.ThrowIfLessThan(window, 1);
        if (policy.OutputTokenReserve is int configuredReserve)
            ArgumentOutOfRangeException.ThrowIfNegative(configuredReserve);
        if (!double.IsFinite(policy.CompactionTriggerRatio) || policy.CompactionTriggerRatio is <= 0 or > 1)
            throw new ArgumentOutOfRangeException(nameof(policy), "Compaction trigger must be in (0, 1].");
        ArgumentOutOfRangeException.ThrowIfNegative(policy.KeepRecentUnits);
        ArgumentOutOfRangeException.ThrowIfNegative(policy.MaxCompactionAttempts);
        ArgumentOutOfRangeException.ThrowIfLessThan(policy.MaxSummaryTokens, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(policy.MaxContributions, 1);
        if (!Enum.IsDefined(policy.UnknownTokenPolicy))
            throw new ArgumentOutOfRangeException(nameof(policy), "Unknown token counting policy.");
        if (options.MaxOutputTokens is int output)
            ArgumentOutOfRangeException.ThrowIfLessThan(output, 1);
        var reserve = policy.OutputTokenReserve ?? options.MaxOutputTokens ?? (policy.ContextWindowTokens.HasValue ? 4096 : 0);
        if (options.MaxOutputTokens is int maximum && reserve < maximum)
            throw new ArgumentException("Output reserve cannot be smaller than ChatOptions.MaxOutputTokens.");
        if (policy.ContextWindowTokens is int limit && reserve >= limit)
            throw new ArgumentException("Output reserve must leave room for input in the context window.");
        return reserve;
    }

    internal static void ValidateLayout(IReadOnlyList<AgentContextUnit> units, AgentContextState state)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(state.Revision);
        if (state.Revision == long.MaxValue)
            throw new ArgumentException("Context revision is exhausted.");
        var coverage = state.Summary?.Coverage ?? [];
        if (state.Summary is { } summary)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(summary.Text);
            ArgumentNullException.ThrowIfNull(summary.Coverage);
            if (coverage.Count == 0)
                throw new ArgumentException("A summary must declare its coverage.");
        }
        long previous = 0;
        foreach (var range in coverage)
        {
            ArgumentNullException.ThrowIfNull(range);
            if (range.FirstSequence <= previous || range.LastSequence < range.FirstSequence)
                throw new ArgumentException("Summary coverage must be positive, ordered and disjoint.");
            previous = range.LastSequence;
        }
        var ranges = coverage.Concat(units.Select(u => new AgentContextCoverage(u.Sequence, u.Sequence)))
            .OrderBy(r => r.FirstSequence);
        long next = 1;
        foreach (var range in ranges)
        {
            if (range.FirstSequence != next || range.LastSequence == long.MaxValue)
                throw new ArgumentException("Context units and coverage must partition the sequence without gaps or overlaps.");
            next = range.LastSequence + 1;
        }
    }

    internal static IReadOnlyList<AgentContextCoverage> MergeCoverage(
        AgentContextSummary? summary, IEnumerable<AgentContextUnit> units)
    {
        var ranges = (summary?.Coverage ?? []).Concat(units.Select(u => new AgentContextCoverage(u.Sequence, u.Sequence)))
            .OrderBy(r => r.FirstSequence);
        var merged = new List<AgentContextCoverage>();
        foreach (var range in ranges)
        {
            if (merged.Count > 0 && merged[^1].LastSequence + 1 == range.FirstSequence)
                merged[^1] = merged[^1] with { LastSequence = range.LastSequence };
            else
                merged.Add(range);
        }
        return merged;
    }
}
