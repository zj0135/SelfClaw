using SelfClaw.AgentContracts.Context.Abstractions;
using SelfClaw.AgentContracts.Context.Dtos;

namespace SelfClaw.AgentCore.Context.Implementations;

public sealed class DefaultCompactionPlanner : IAgentCompactionPlanner
{
    public ValueTask<AgentCompactionPlan?> PlanAsync(AgentCompactionPlanningRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        if (request.Policy.ContextWindowTokens is not int window || request.Count.InputTokens is not long tokens
            || tokens < Math.Min(window * request.Policy.CompactionTriggerRatio, window - request.OutputTokenReserve))
            return ValueTask.FromResult<AgentCompactionPlan?>(null);
        var eligible = request.EligibleSequences.ToHashSet();
        var selected = request.Units.Take(Math.Max(0, request.Units.Count - request.Policy.KeepRecentUnits))
            .Where(unit => eligible.Contains(unit.Sequence)).Select(unit => unit.Sequence).ToArray();
        return ValueTask.FromResult<AgentCompactionPlan?>(selected.Length == 0 ? null
            : new(request.Revision, selected, request.Policy.MaxSummaryTokens));
    }
}
