using System.Text.Json;
using Microsoft.Extensions.AI;
using SelfClaw.AgentContracts.Context.Dtos;
using SelfClaw.AgentContracts.Tools.Dtos;

namespace SelfClaw.AgentCore.Runtime.Implementations;

internal static class AgentSnapshot
{
    internal static AgentStoredContribution Contribution(AgentStoredContribution item) => item with
    {
        Contribution = item.Contribution with { Messages = item.Contribution.Messages.Select(Message).ToArray() }
    };

    internal static AgentContextUnit Unit(AgentContextUnit unit) =>
        unit with { Messages = unit.Messages.Select(Message).ToArray() };

    internal static AgentContextSummary? Summary(AgentContextSummary? summary) =>
        summary is null ? null : summary with { Coverage = summary.Coverage.ToArray() };

    internal static UsageDetails? Usage(UsageDetails? usage)
    {
        if (usage is null)
            return null;
        var copy = new UsageDetails();
        copy.Add(usage);
        return copy;
    }

    internal static ChatMessage Message(ChatMessage source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var copy = source.Clone();
        copy.Contents = source.Contents.Select(AgentContentSnapshot.Copy).ToList();
        copy.AdditionalProperties = Properties(source.AdditionalProperties);
        return copy;
    }

    internal static ChatResponseUpdate Update(ChatResponseUpdate source)
    {
        var copy = source.Clone();
        copy.Contents = source.Contents.Select(AgentContentSnapshot.Copy).ToList();
        copy.AdditionalProperties = Properties(source.AdditionalProperties);
        return copy;
    }

    internal static object? Value(object? value) => value switch
    {
        null => null,
        string text => text,
        AIContent content => AgentContentSnapshot.Copy(content),
        IEnumerable<AIContent> contents => contents.Select(AgentContentSnapshot.Copy).ToArray(),
        JsonElement json => json.Clone(),
        _ => JsonSerializer.SerializeToElement(value, value.GetType(), AIJsonUtilities.DefaultOptions)
    };

    internal static AgentToolCall Call(FunctionCallContent call) =>
        new(call.CallId, call.Name, (call.Arguments ?? new Dictionary<string, object?>())
            .ToDictionary(pair => pair.Key, pair => Value(pair.Value), StringComparer.Ordinal));

    internal static AgentToolCall Call(AgentToolCall call) =>
        call with { Arguments = call.Arguments.ToDictionary(pair => pair.Key, pair => Value(pair.Value)) };

    internal static AgentToolResult Result(AgentToolResult result) => result with { Value = Value(result.Value) };

    internal static AdditionalPropertiesDictionary? Properties(AdditionalPropertiesDictionary? source) =>
        source is null ? null : new(source);
}
