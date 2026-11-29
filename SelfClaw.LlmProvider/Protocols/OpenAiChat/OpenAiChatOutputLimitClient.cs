using Microsoft.Extensions.AI;
using OpenAI.Chat;
using ChatMessage = Microsoft.Extensions.AI.ChatMessage;

namespace SelfClaw.LlmProvider.Protocols.OpenAiChat;

/// <summary>Maps the actual call's output budget for compatible endpoints that require max_tokens.</summary>
internal sealed class OpenAiChatOutputLimitClient : DelegatingChatClient
{
    internal OpenAiChatOutputLimitClient(IChatClient inner) : base(inner)
    {
    }

    public override Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages,
        ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messages);
        return base.GetResponseAsync(messages, PrepareOptions(options), cancellationToken);
    }

    public override IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages,
        ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messages);
        return base.GetStreamingResponseAsync(messages, PrepareOptions(options), cancellationToken);
    }

    private static ChatOptions? PrepareOptions(ChatOptions? options)
    {
        if (options?.MaxOutputTokens is not { } limit)
            return options;
        var copy = options.Clone();
        var rawFactory = options.RawRepresentationFactory;
        copy.RawRepresentationFactory = client =>
        {
            var raw = rawFactory?.Invoke(client) as ChatCompletionOptions ?? new ChatCompletionOptions();
#pragma warning disable SCME0001
            raw.Patch.Set("$.max_tokens"u8, limit);
            raw.Patch.Remove("$.max_completion_tokens"u8);
#pragma warning restore SCME0001
            return raw;
        };
        return copy;
    }
}
