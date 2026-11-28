using Anthropic;
using Anthropic.Core;
using Anthropic.Models.Messages;
using Microsoft.Extensions.AI;
using SelfClaw.LlmProvider.Chat.Implementations;
using SelfClaw.LlmProvider.Protocols.Abstractions;
using SelfClaw.LlmProvider.Profiles.Dtos;
using SelfClaw.LlmProvider.Protocols.Dtos;
using SelfClaw.LlmProvider.Protocols.Implementations;

namespace SelfClaw.LlmProvider.Protocols.AnthropicMessages;

/// <summary>
/// Anthropic Messages 协议，走官方 SDK 的 IChatClient 集成。协议内的思考与输出上限是强类型的，
/// 因此这条协议暂时不接受厂商专有字段——参数表只在 OpenAI 族协议上生效。
/// </summary>
internal sealed class AnthropicMessagesEngine : ILlmProtocolEngine
{
    private const int DefaultMaxTokens = 4096;

    public string Protocol => LlmProtocols.AnthropicMessages;

    public IChatClient CreateChatClient(LlmProtocolContext context, HttpClient httpClient)
    {
        LlmProtocolParameters.RequireEmpty(context);
        var options = new ClientOptions
        {
            ApiKey = context.Connection.Credential.Value,
            AuthToken = null,
            BaseUrl = context.Connection.Endpoint.AbsoluteUri,
            HttpClient = httpClient
        };

        return new AnthropicClient(options).AsIChatClient(context.Model.ModelId, context.Model.Limits.MaxOutputTokens);
    }

    public ChatOptions CreateChatOptions(LlmProtocolContext context, IReadOnlyList<AITool> tools)
    {
        LlmProtocolParameters.RequireEmpty(context);
        var options = LlmChatOptions.Create(context, _ => CreateReasoningOptions(context.Model));
        return options;
    }

    private static MessageCreateParams? CreateReasoningOptions(LlmModel model)
    {
        if (model.ReasoningEffort is not { Length: > 0 } effort)
        {
            return null;
        }

        return new MessageCreateParams
        {
            Model = model.ModelId,
            Messages = [],
            MaxTokens = model.Limits.MaxOutputTokens ?? DefaultMaxTokens,
            Thinking = effort == "none" ? new ThinkingConfigDisabled() : new ThinkingConfigAdaptive(),
            OutputConfig = effort == "none"
                ? null
                : new OutputConfig
                {
                    Effort = effort switch
                    {
                        "minimal" or "low" => Effort.Low,
                        "medium" => Effort.Medium,
                        "high" => Effort.High,
                        _ => Effort.Max
                    }
                }
        };
    }
}
