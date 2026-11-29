using System.Text.Json;
using Microsoft.Extensions.AI;
using SelfClaw.LlmProvider.Protocols.Abstractions;
using SelfClaw.LlmProvider.Protocols.Dtos;
using SelfClaw.LlmProvider.Protocols.Implementations;

namespace SelfClaw.Tests.LlmProvider;

internal sealed class MarkedChatEngine : ILlmProtocolEngine
{
    private readonly ILlmProtocolEngine _inner = LlmProtocolRegistry.CreateDefault().GetRequired(LlmProtocols.OpenAiChat);

    public string Protocol => LlmProtocols.OpenAiChat;

    public IChatClient CreateChatClient(LlmProtocolContext context, HttpClient httpClient) =>
        _inner.CreateChatClient(context, httpClient);

    public ChatOptions CreateChatOptions(LlmProtocolContext context, IReadOnlyList<AITool> tools)
    {
        var parameters = context.Parameters.ToDictionary(pair => pair.Key, pair => pair.Value);
        parameters["$.provider_marker"] = JsonSerializer.SerializeToElement("custom");
        return _inner.CreateChatOptions(context with { Parameters = parameters }, tools);
    }
}
