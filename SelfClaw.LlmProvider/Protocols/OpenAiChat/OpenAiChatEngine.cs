using Microsoft.Extensions.AI;
using OpenAI.Chat;
using SelfClaw.LlmProvider.Chat.Implementations;
using SelfClaw.LlmProvider.Protocols.Abstractions;
using SelfClaw.LlmProvider.Protocols.Dtos;
using SelfClaw.LlmProvider.Protocols.Implementations;
using OpenAIChatClient = OpenAI.Chat.ChatClient;
using OpenAIChatCompletionOptions = OpenAI.Chat.ChatCompletionOptions;
using OpenAIClientOptions = OpenAI.OpenAIClientOptions;
using System.ClientModel;
using System.ClientModel.Primitives;

#pragma warning disable SCME0001

namespace SelfClaw.LlmProvider.Protocols.OpenAiChat;

/// <summary>OpenAI Chat Completions 协议。</summary>
internal sealed class OpenAiChatEngine : ILlmProtocolEngine
{
    private readonly bool _useLegacyOutputTokenLimit;

    internal OpenAiChatEngine(bool useLegacyOutputTokenLimit = false)
    {
        _useLegacyOutputTokenLimit = useLegacyOutputTokenLimit;
    }

    public string Protocol => LlmProtocols.OpenAiChat;

    public IChatClient CreateChatClient(LlmProtocolContext context, HttpClient httpClient)
    {
        var client = new OpenAIChatClient(
            context.Model.ModelId,
            new ApiKeyCredential(context.Connection.Credential.Value),
            CreateClientOptions(context, httpClient));
        IChatClient chatClient = client.AsIChatClient();
        if (_useLegacyOutputTokenLimit)
            chatClient = new OpenAiChatOutputLimitClient(chatClient);
        return context.Vendor.Protocols[Protocol].ReplayReasoning
            ? new OpenAiChatReasoningReplayClient(chatClient)
            : chatClient;
    }

    public ChatOptions CreateChatOptions(LlmProtocolContext context, IReadOnlyList<AITool> tools)
        => LlmChatOptions.Create(context, _ => BuildRawOptions(context));

    private static OpenAIClientOptions CreateClientOptions(LlmProtocolContext context, HttpClient httpClient) =>
        new()
        {
            Endpoint = context.Connection.Endpoint,
            Transport = new HttpClientPipelineTransport(httpClient)
        };

    private static OpenAIChatCompletionOptions BuildRawOptions(LlmProtocolContext context)
    {
        var raw = new OpenAIChatCompletionOptions();
        OpenAiRequestPatch.Apply(ref raw.Patch, context.Parameters);
        return raw;
    }
}

#pragma warning restore SCME0001
