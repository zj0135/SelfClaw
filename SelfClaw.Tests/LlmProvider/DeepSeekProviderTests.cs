using System.Net;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.AI;
using SelfClaw.LlmProvider.Client.Dtos;
using SelfClaw.LlmProvider.Client.Implementations;
using SelfClaw.LlmProvider.Profiles.Dtos;
using SelfClaw.LlmProvider.Protocols.Dtos;
using SelfClaw.LlmProvider.Transport.Implementations;

namespace SelfClaw.Tests.LlmProvider;

public sealed class DeepSeekProviderTests
{
    [Theory]
    [InlineData(null, null, null)]
    [InlineData("none", "disabled", null)]
    [InlineData("minimal", "enabled", "low")]
    [InlineData("low", "enabled", "low")]
    [InlineData("medium", "enabled", "high")]
    [InlineData("high", "enabled", "high")]
    [InlineData("xhigh", "enabled", "high")]
    [InlineData("max", "enabled", "max")]
    [InlineData("ultra", "enabled", "max")]
    public async Task Thinking_and_effort_have_explicit_provider_semantics(string? effort, string? thinking, string? expectedEffort)
    {
        using var handler = new LlmTestHandler();
        var factory = LlmClientFactory.CreateDefault(LlmTransports.FromHandler(handler));
        using var lease = factory.CreateChatClient(factory.CreateConnection("deepseek", "key"),
            new LlmModel("test-model", ReasoningEffort: effort));

        await lease.Client.GetResponseAsync("hello", lease.Options);

        using var document = JsonDocument.Parse(handler.Requests.Single().Body ?? "{}");
        var root = document.RootElement;
        root.TryGetProperty("thinking", out var actualThinking).Should().Be(thinking is not null);
        if (thinking is not null) actualThinking.GetProperty("type").GetString().Should().Be(thinking);
        root.TryGetProperty("reasoning_effort", out var actualEffort).Should().Be(expectedEffort is not null);
        if (expectedEffort is not null) actualEffort.GetString().Should().Be(expectedEffort);
    }

    [Fact]
    public async Task Typed_effort_overrides_options_without_mutating_the_callers_model()
    {
        using var handler = new LlmTestHandler();
        var factory = LlmClientFactory.CreateDefault(LlmTransports.FromHandler(handler));
        var options = new Dictionary<string, JsonElement>
        {
            ["thinking.type"] = JsonSerializer.SerializeToElement("disabled"),
            ["reasoning_effort"] = JsonSerializer.SerializeToElement("low")
        };
        var model = new LlmModel("test-model", Options: options, ReasoningEffort: "high", Sampling: new(0.2, 0.97));
        using var lease = factory.CreateChatClient(factory.CreateConnection("deepseek", "key"), model);

        await lease.Client.GetResponseAsync("hello", lease.Options);

        using var document = JsonDocument.Parse(handler.Requests.Single().Body ?? "{}");
        document.RootElement.GetProperty("thinking").GetProperty("type").GetString().Should().Be("enabled");
        document.RootElement.GetProperty("reasoning_effort").GetString().Should().Be("high");
        document.RootElement.TryGetProperty("temperature", out _).Should().BeFalse();
        lease.Options.TopP.Should().BeApproximately(0.97f, 0.0001f);
        model.Protocol.Should().BeNull();
        model.Sampling.Temperature.Should().Be(0.2);
        options["thinking.type"].GetString().Should().Be("disabled");
        options["reasoning_effort"].GetString().Should().Be("low");
    }

    [Fact]
    public async Task Explicit_nonthinking_retains_sampling_and_output_budget()
    {
        using var handler = new LlmTestHandler();
        var factory = LlmClientFactory.CreateDefault(LlmTransports.FromHandler(handler));
        using var lease = factory.CreateChatClient(factory.CreateConnection("deepseek", "key"),
            new LlmModel("test-model", ReasoningEffort: "none", Sampling: new(0.2), Limits: new(MaxOutputTokens: 1234)));

        await lease.Client.GetResponseAsync("hello", lease.Options);

        using var document = JsonDocument.Parse(handler.Requests.Single().Body ?? "{}");
        document.RootElement.GetProperty("temperature").GetDouble().Should().BeApproximately(0.2, 0.0001);
        document.RootElement.GetProperty("max_tokens").GetInt32().Should().Be(1234);
        document.RootElement.TryGetProperty("max_completion_tokens", out _).Should().BeFalse();
    }

    [Fact]
    public void Invalid_effort_fails_before_creating_a_request()
    {
        using var handler = new LlmTestHandler();
        var factory = LlmClientFactory.CreateDefault(LlmTransports.FromHandler(handler));
        var create = () => factory.CreateChatClient(factory.CreateConnection("deepseek", "key"),
            new LlmModel("test-model", ReasoningEffort: "invalid"));

        create.Should().Throw<ArgumentException>();
        handler.Requests.Should().BeEmpty();
    }

    [Theory]
    [InlineData(null)]
    [InlineData(1234)]
    public async Task Output_budget_follows_each_calls_options_without_changing_the_lease(int? initialLimit)
    {
        using var handler = new LlmTestHandler();
        var factory = LlmClientFactory.CreateDefault(LlmTransports.FromHandler(handler));
        using var lease = factory.CreateChatClient(factory.CreateConnection("deepseek", "key"),
            new LlmModel("test-model", Limits: new(MaxOutputTokens: initialLimit)));
        var options = lease.Options.Clone();
        options.MaxOutputTokens = 321;
        await lease.Client.GetResponseAsync("first", options);
        options.MaxOutputTokens = 42;
        await lease.Client.GetResponseAsync("second", options);

        using var first = JsonDocument.Parse(handler.Requests[0].Body ?? "{}");
        using var second = JsonDocument.Parse(handler.Requests[1].Body ?? "{}");
        first.RootElement.GetProperty("max_tokens").GetInt32().Should().Be(321);
        second.RootElement.GetProperty("max_tokens").GetInt32().Should().Be(42);
        second.RootElement.TryGetProperty("max_completion_tokens", out _).Should().BeFalse();
        lease.Options.MaxOutputTokens.Should().Be(initialLimit);
    }

    [Fact]
    public async Task Streaming_reasoning_and_tools_can_be_replayed_without_affecting_OpenAi()
    {
        using var handler = new LlmTestHandler
        {
            Respond = (_, count) => count == 1 ? new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""
                    data: {"id":"x","object":"chat.completion.chunk","created":0,"model":"test-model","choices":[{"index":0,"delta":{"role":"assistant","reasoning_content":"inspect weather"}}]}

                    data: {"id":"x","object":"chat.completion.chunk","created":0,"model":"test-model","choices":[{"index":0,"delta":{"tool_calls":[{"index":0,"id":"call_1","type":"function","function":{"name":"weather","arguments":"{}"}}]},"finish_reason":"tool_calls"}]}

                    data: [DONE]


                    """, Encoding.UTF8, "text/event-stream")
            } : LlmTestHandler.JsonResponse("""
                {"id":"y","object":"chat.completion","created":0,"model":"test-model",
                 "choices":[{"index":0,"message":{"role":"assistant","content":"sunny"},"finish_reason":"stop"}]}
                """)
        };
        var factory = LlmClientFactory.CreateDefault(LlmTransports.FromHandler(handler));
        var tools = new LlmRequestOptions(Tools: [AIFunctionFactory.Create(() => "sunny", "weather")]);
        using var deepSeek = factory.CreateChatClient(factory.CreateConnection("deepseek", "key"), "test-model", tools);
        var streamOptions = deepSeek.Options.Clone();
        streamOptions.MaxOutputTokens = 123;
        var contents = new List<AIContent>();
        await foreach (var update in deepSeek.Client.GetStreamingResponseAsync("weather?", streamOptions))
            contents.AddRange(update.Contents);
        using var initial = JsonDocument.Parse(handler.Requests[0].Body ?? "{}");
        initial.RootElement.GetProperty("max_tokens").GetInt32().Should().Be(123);
        initial.RootElement.TryGetProperty("max_completion_tokens", out _).Should().BeFalse();
        contents.OfType<TextReasoningContent>().Select(content => content.Text).Should().Contain("inspect weather");
        var call = contents.OfType<FunctionCallContent>().Should().ContainSingle().Subject;
        call.CallId.Should().Be("call_1");
        var history = new ChatMessage[]
        {
            new(ChatRole.User, "weather?"), new(ChatRole.Assistant, contents),
            new(ChatRole.Tool, [new FunctionResultContent(call.CallId, "sunny")])
        };

        await deepSeek.Client.GetResponseAsync(history, deepSeek.Options);
        using var openAi = factory.CreateChatClient(factory.CreateConnection("openai", "key"),
            new LlmModel("test-model", LlmProtocols.OpenAiChat), tools);
        await openAi.Client.GetResponseAsync(history, openAi.Options);

        using var replay = JsonDocument.Parse(handler.Requests[1].Body ?? "{}");
        var assistant = replay.RootElement.GetProperty("messages")[1];
        assistant.GetProperty("reasoning_content").GetString().Should().Be("inspect weather");
        assistant.GetProperty("tool_calls")[0].GetProperty("id").GetString().Should().Be("call_1");
        using var standard = JsonDocument.Parse(handler.Requests[2].Body ?? "{}");
        standard.RootElement.GetProperty("messages")[1].TryGetProperty("reasoning_content", out _).Should().BeFalse();
        history[1].RawRepresentation.Should().BeNull();
    }
}
