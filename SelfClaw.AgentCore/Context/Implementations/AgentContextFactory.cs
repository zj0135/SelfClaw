using Microsoft.Extensions.AI;
using SelfClaw.AgentContracts.Context.Dtos;
using SelfClaw.AgentContracts.Runtime.Dtos;
using SelfClaw.AgentCore.Runtime.Implementations;

namespace SelfClaw.AgentCore.Context.Implementations;

internal static class AgentContextFactory
{
    internal static AgentConversationContext Create(AgentInput input)
    {
        ArgumentNullException.ThrowIfNull(input.Messages);
        if (input.State is not null)
            ArgumentNullException.ThrowIfNull(input.State.Messages);
        foreach (var item in input.State?.Contributions ?? [])
        {
            ArgumentNullException.ThrowIfNull(item);
            ArgumentException.ThrowIfNullOrWhiteSpace(item.SourceId);
            AgentContributionRules.Validate(item.Contribution, true);
        }
        var history = (input.State?.Messages ?? []).Select(AgentSnapshot.Message).ToArray();
        var incoming = input.Messages.Select(AgentSnapshot.Message).ToArray();
        AgentValidation.History(history.Concat(incoming));
        var units = input.State?.Context is { } layout ? ReadLayout(history, layout)
            : Group(history, 1, AgentContextRetention.Compressible);
        var summary = AgentSnapshot.Summary(input.State?.Context?.Summary);
        var highest = Math.Max(units.LastOrDefault()?.Sequence ?? 0, summary?.Coverage.LastOrDefault()?.LastSequence ?? 0);
        units.AddRange(Group(incoming, checked(highest + 1), AgentContextRetention.CurrentRun));
        return new AgentConversationContext(units, summary,
            checked((input.State?.Context?.Revision ?? 0) + (incoming.Length > 0 ? 1 : 0)),
            input.State?.Contributions?.Where(item => item.Contribution.Scope == AgentContributionScope.Conversation));
    }

    private static List<AgentContextUnit> ReadLayout(ChatMessage[] messages, AgentContextState layout)
    {
        ArgumentNullException.ThrowIfNull(layout.Spans);
        var units = new List<AgentContextUnit>();
        var offset = 0;
        long previous = 0;
        foreach (var span in layout.Spans)
        {
            ArgumentNullException.ThrowIfNull(span);
            if (span.Sequence <= previous || span.MessageCount <= 0 || span.MessageCount > messages.Length - offset
                || !Enum.IsDefined(span.Retention))
                throw new ArgumentException("Invalid context span.");
            var contents = messages.Skip(offset).Take(span.MessageCount).ToArray();
            AgentValidation.History(contents);
            if (units.Count > 0 && IsImageFollowUp(contents[0])
                && units[^1].Messages.LastOrDefault(message => !IsImageFollowUp(message))?.Role == ChatRole.Tool)
                throw new ArgumentException("A context span splits tool image follow-up messages.");
            if (contents.Any(IsInstruction) && span.Retention != AgentContextRetention.Persistent)
                throw new ArgumentException("Instruction messages must be persistently retained.");
            var retention = span.Retention == AgentContextRetention.CurrentRun
                ? AgentContextRetention.Compressible : span.Retention;
            units.Add(new(span.Sequence, contents, retention));
            offset += span.MessageCount;
            previous = span.Sequence;
        }
        if (offset != messages.Length)
            throw new ArgumentException("Context spans must describe every stored message exactly once.");
        AgentContextRules.ValidateLayout(units, layout);
        return units;
    }

    private static List<AgentContextUnit> Group(IEnumerable<ChatMessage> messages, long sequence,
        AgentContextRetention retention)
    {
        var units = new List<AgentContextUnit>();
        var batch = new List<ChatMessage>();
        var pending = new HashSet<string>(StringComparer.Ordinal);
        var acceptsImageFollowUps = false;
        foreach (var message in messages)
        {
            if (acceptsImageFollowUps && IsImageFollowUp(message))
            {
                // Chat-style image tool adapters may place images in a user message after the tool batch.
                var unit = units[^1];
                units[^1] = unit with { Messages = unit.Messages.Append(message).ToArray() };
                continue;
            }
            acceptsImageFollowUps = false;
            batch.Add(message);
            foreach (var call in message.Contents.OfType<FunctionCallContent>().Where(c => !c.InformationalOnly))
                pending.Add(call.CallId);
            foreach (var result in message.Contents.OfType<FunctionResultContent>())
                pending.Remove(result.CallId);
            if (pending.Count != 0)
                continue;
            units.Add(new(sequence, batch.ToArray(), batch.Any(IsInstruction) ? AgentContextRetention.Persistent : retention));
            acceptsImageFollowUps = message.Role == ChatRole.Tool;
            sequence = checked(sequence + 1);
            batch.Clear();
        }
        if (batch.Count > 0)
            throw new ArgumentException("A context boundary splits an unresolved tool batch.");
        return units;
    }

    private static bool IsImageFollowUp(ChatMessage message) => message.Role == ChatRole.User
        && message.Contents.Any(content => content is DataContent or UriContent);

    private static bool IsInstruction(ChatMessage message) => message.Role == ChatRole.System || message.Role.Value == "developer";
}
