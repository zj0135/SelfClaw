using Microsoft.Extensions.AI;
using OpenAI.Responses;
using SelfClaw.LlmProvider.Chat.Implementations;
using SelfClaw.LlmProvider.Protocols.Implementations;
using SelfClaw.LlmProvider.Protocols.Abstractions;
using SelfClaw.LlmProvider.Protocols.Dtos;
using System.ClientModel;
using System.ClientModel.Primitives;
using OpenAIResponsesClient = OpenAI.Responses.ResponsesClient;
using OpenAICreateResponseOptions = OpenAI.Responses.CreateResponseOptions;

#pragma warning disable OPENAI001

namespace SelfClaw.LlmProvider.Protocols.OpenAiResponses;

/// <summary>
/// OpenAI Responses 协议。思考只由显式模型选项驱动，绝不从"是否启用了推理"派生，
/// 否则会给不支持该参数的模型塞进非法字段。
/// </summary>
internal sealed class OpenAiResponsesEngine : ILlmProtocolEngine
{
    public string Protocol => LlmProtocols.OpenAiResponses;

    public IChatClient CreateChatClient(LlmProtocolContext context, HttpClient httpClient)
    {
        var client = new OpenAIResponsesClient(
            new ApiKeyCredential(context.Connection.Credential.Value),
            CreateClientOptions(context, httpClient));
        return new OpenAiResponsesReplayClient(client.AsIChatClient(context.Model.ModelId));
    }

    public ChatOptions CreateChatOptions(LlmProtocolContext context, IReadOnlyList<AITool> tools) =>
        LlmChatOptions.Create(context, _ => BuildRawOptions(context));

    private static ResponsesClientOptions CreateClientOptions(LlmProtocolContext context, HttpClient httpClient) =>
        new()
        {
            Endpoint = context.Connection.Endpoint,
            Transport = new HttpClientPipelineTransport(httpClient)
        };

    private static OpenAICreateResponseOptions BuildRawOptions(LlmProtocolContext context)
    {
        var raw = new OpenAICreateResponseOptions();
        // SDK patches propagate known nested paths into typed objects before serialization.
        if (context.Parameters.Keys.Any(path => path.StartsWith("$.reasoning.", StringComparison.Ordinal)))
            raw.ReasoningOptions = new ResponseReasoningOptions();
        OpenAiRequestPatch.Apply(ref raw.Patch, context.Parameters);
        // 此协议的 raw 选项优先于 ChatOptions，因此调用方解析好的输出预算也写入 raw。
        if (context.Model.Limits.MaxOutputTokens is { } maxOutputTokens)
        {
            raw.MaxOutputTokenCount = maxOutputTokens;
        }

        return raw;
    }
}

#pragma warning restore OPENAI001
