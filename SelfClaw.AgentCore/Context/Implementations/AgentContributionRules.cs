using Microsoft.Extensions.AI;
using SelfClaw.AgentContracts.Context.Dtos;

namespace SelfClaw.AgentCore.Context.Implementations;

internal static class AgentContributionRules
{
    internal static void Validate(AgentContextContribution contribution, bool allowInstructions)
    {
        ArgumentNullException.ThrowIfNull(contribution);
        ArgumentException.ThrowIfNullOrWhiteSpace(contribution.Id);
        ArgumentNullException.ThrowIfNull(contribution.Messages);
        if (!Enum.IsDefined(contribution.Scope) || !Enum.IsDefined(contribution.Update) || contribution.Messages.Count == 0)
            throw new ArgumentException("Invalid contribution scope, update or empty content.");
        foreach (var message in contribution.Messages)
        {
            ArgumentNullException.ThrowIfNull(message);
            var instruction = message.Role == ChatRole.System || message.Role.Value == "developer";
            if ((instruction && !allowInstructions) || (!instruction && message.Role != ChatRole.User)
                || message.Contents.Any(content => content is FunctionCallContent or FunctionResultContent))
                throw new ArgumentException("Contributions require authorized roles and cannot contain tool protocol messages.");
        }
    }

    internal static void ValidateStored(IReadOnlyList<AgentStoredContribution> contributions,
        IReadOnlyList<AgentContextSource> sources, int maximum)
    {
        if (contributions.Count > maximum)
            throw new ArgumentException("Context contribution limit exceeded.");
        var identifiers = new HashSet<(string, string)>();
        foreach (var item in contributions)
        {
            ArgumentNullException.ThrowIfNull(item);
            ArgumentException.ThrowIfNullOrWhiteSpace(item.SourceId);
            Validate(item.Contribution, sources.Any(source => source.Id == item.SourceId && source.AllowInstructions));
            if (!identifiers.Add((item.SourceId, item.Contribution.Id)))
                throw new ArgumentException("Duplicate stored contribution.");
        }
    }
}
