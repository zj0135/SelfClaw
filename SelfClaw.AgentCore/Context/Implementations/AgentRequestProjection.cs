using Microsoft.Extensions.AI;
using SelfClaw.AgentContracts.Context.Abstractions;
using SelfClaw.AgentContracts.Context.Dtos;
using SelfClaw.AgentCore.Runtime.Implementations;

namespace SelfClaw.AgentCore.Context.Implementations;

internal sealed class AgentRequestProjection
{
    private readonly IAgentContextProjector _projector;

    internal AgentRequestProjection(IAgentContextProjector? projector) => _projector = projector ?? new DefaultContextProjector();

    internal async ValueTask<IReadOnlyList<ChatMessage>> ComposeAsync(AgentConversationContext context,
        CancellationToken cancellationToken)
    {
        var summary = context.Summary;
        var contributions = context.Contributions;
        var projection = await _projector.ProjectAsync(new(AgentSnapshot.Summary(summary),
            contributions.Select(AgentSnapshot.Contribution).ToArray()), cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(projection);
        ArgumentNullException.ThrowIfNull(projection.Contributions);
        if ((projection.SummaryRole != ChatRole.User && projection.SummaryRole != ChatRole.Assistant)
            || !Enum.IsDefined(projection.SummaryPosition) || projection.SummaryPrefix is null)
            throw new ArgumentException("Invalid summary projection; summaries cannot become system instructions.");
        var before = new List<ChatMessage>();
        var after = new List<ChatMessage>();
        if (summary is not null)
            (projection.SummaryPosition == AgentContextPosition.BeforeHistory ? before : after)
                .Add(new(projection.SummaryRole, projection.SummaryPrefix + summary.Text));
        AddContributions(contributions, projection, before, after);
        var history = context.Units.SelectMany(unit => unit.Messages).Select(AgentSnapshot.Message).ToList();
        var index = history.TakeWhile(message => message.Role == ChatRole.System || message.Role.Value == "developer").Count();
        history.InsertRange(index, before);
        history.AddRange(after);
        AgentValidation.History(history);
        return history;
    }

    private static void AddContributions(IReadOnlyList<AgentStoredContribution> contributions,
        AgentContextProjection projection, List<ChatMessage> before, List<ChatMessage> after)
    {
        var remaining = contributions.ToDictionary(item => (item.SourceId, item.Contribution.Id));
        foreach (var selection in projection.Contributions)
        {
            ArgumentNullException.ThrowIfNull(selection);
            if (!Enum.IsDefined(selection.Position)
                || !remaining.Remove((selection.SourceId, selection.ContributionId), out var item))
                throw new ArgumentException("Projection contains duplicate or unknown contributions.");
            (selection.Position == AgentContextPosition.BeforeHistory ? before : after)
                .AddRange(item.Contribution.Messages.Select(AgentSnapshot.Message));
        }
        if (remaining.Count != 0)
            throw new ArgumentException("Projection cannot silently omit active contributions.");
    }
}
