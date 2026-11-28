using Microsoft.Extensions.AI;
using SelfClaw.LlmProvider.Protocols.Abstractions;
using SelfClaw.LlmProvider.Protocols.Dtos;

namespace SelfClaw.Tests.LlmProvider;

internal sealed class FailingLlmOptionsEngine : ILlmProtocolEngine
{
    public string Protocol => "fail-options";
    internal bool ClientDisposed { get; private set; }
    internal bool ThrowOnDispose { get; init; }

    public IChatClient CreateChatClient(LlmProtocolContext context, HttpClient httpClient)
        => new TestClient(() =>
        {
            ClientDisposed = true;
            if (ThrowOnDispose) throw new InvalidOperationException("dispose failed");
        });

    public ChatOptions CreateChatOptions(LlmProtocolContext context, IReadOnlyList<AITool> tools)
        => throw new InvalidOperationException("options failed");

    private sealed class TestClient(Action onDispose) : IChatClient
    {
        public void Dispose() => onDispose();
        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages,
            ChatOptions? options = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
