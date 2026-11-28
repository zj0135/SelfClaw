using Microsoft.Extensions.AI;
using SelfClaw.LlmProvider.Protocols.Dtos;

namespace SelfClaw.LlmProvider.Chat.Implementations;

internal static class LlmChatOptions
{
    internal static ChatOptions Create(LlmProtocolContext context, Func<IChatClient, object?>? rawFactory)
    {
        var tools = context.Options.Tools ?? [];
        return new ChatOptions
        {
            Temperature = context.Model.Sampling.Temperature is { } temperature ? (float)temperature : null,
            TopP = context.Model.Sampling.TopP is { } topP ? (float)topP : null,
            MaxOutputTokens = context.Model.Limits.MaxOutputTokens,
            ToolMode = tools.Count > 0 ? ChatToolMode.Auto : ChatToolMode.None,
            Tools = tools.Count > 0 ? tools.ToList() : null,
            RawRepresentationFactory = rawFactory
        };
    }
}