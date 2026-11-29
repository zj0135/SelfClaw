using System.Text.Json;
using Microsoft.Extensions.AI;
using SelfClaw.AgentContracts.Context.Dtos;

namespace SelfClaw.AgentCore.Context.Implementations;

internal static class AgentCompactionText
{
    internal static string Serialize(AgentCompactionRequest request) => JsonSerializer.Serialize(new
    {
        previousSummary = request.PreviousSummary?.Text,
        units = request.Units.Select(unit => new
        {
            unit.Sequence,
            messages = unit.Messages.Select(message => new
            {
                role = message.Role.Value,
                content = message.Contents.Select(Content)
            })
        })
    }, AIJsonUtilities.DefaultOptions);

    private static object? Content(AIContent content) => content switch
    {
        TextContent text => text.Text,
        TextReasoningContent reasoning => new { reasoning = reasoning.Text },
        DataContent data => new { attachment = data.MediaType, data.Name },
        UriContent uri => new { attachment = uri.MediaType },
        FunctionCallContent call => new { callId = call.CallId, tool = call.Name, arguments = call.Arguments },
        FunctionResultContent result => new { callId = result.CallId, result = Value(result.Result) },
        _ => new { omittedContentType = content.GetType().Name }
    };

    private static object? Value(object? value) => value switch
    {
        AIContent content => Content(content),
        IEnumerable<AIContent> contents => contents.Select(Content).ToArray(),
        _ => value
    };
}
