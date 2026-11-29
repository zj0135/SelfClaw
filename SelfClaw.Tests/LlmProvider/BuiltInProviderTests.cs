using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.AI;
using SelfClaw.LlmProvider.Client.Implementations;
using SelfClaw.LlmProvider.Connections.Dtos;
using SelfClaw.LlmProvider.Errors;
using SelfClaw.LlmProvider.Profiles.Dtos;
using SelfClaw.LlmProvider.Protocols.Dtos;
using SelfClaw.LlmProvider.Transport.Implementations;

namespace SelfClaw.Tests.LlmProvider;

public sealed class BuiltInProviderTests
{
    [Theory]
    [InlineData("openai", "https://api.openai.com/v1/responses", "Authorization", "Bearer key")]
    [InlineData("anthropic", "https://api.anthropic.com/v1/messages", "x-api-key", "key")]
    [InlineData("deepseek", "https://api.deepseek.com/chat/completions", "Authorization", "Bearer key")]
    public async Task Provider_model_and_key_are_sufficient_for_chat(string provider, string endpoint, string header, string value)
    {
        using var handler = new LlmTestHandler();
        var factory = LlmClientFactory.CreateDefault(LlmTransports.FromHandler(handler));
        using var lease = factory.CreateChatClient(factory.CreateConnection(provider, "key"), "test-model");

        var response = await lease.Client.GetResponseAsync("hello", lease.Options);

        response.Text.Should().Be("ok");
        var request = handler.Requests.Should().ContainSingle().Subject;
        request.Uri.Should().Be(new Uri(endpoint));
        request.Headers[header].Should().Be(value);
        lease.Model.Protocol.Should().NotBeNullOrEmpty();
    }

    [Theory]
    [InlineData(LlmProtocols.OpenAiChat, "reasoning_effort")]
    [InlineData(LlmProtocols.OpenAiResponses, "reasoning")]
    public async Task OpenAi_protocol_override_and_reasoning_mapping_are_applied(string protocol, string field)
    {
        using var handler = new LlmTestHandler();
        var factory = LlmClientFactory.CreateDefault(LlmTransports.FromHandler(handler));
        using var lease = factory.CreateChatClient(factory.CreateConnection("openai", "key"),
            new LlmModel("test-model", protocol, ReasoningEffort: "high"));

        await lease.Client.GetResponseAsync("hello", lease.Options);

        using var body = JsonDocument.Parse(handler.Requests.Single().Body ?? "{}");
        var reasoning = body.RootElement.GetProperty(field);
        (protocol == LlmProtocols.OpenAiChat ? reasoning.GetString() : reasoning.GetProperty("effort").GetString())
            .Should().Be("high");
        body.RootElement.TryGetProperty("thinking", out _).Should().BeFalse();
    }

    [Fact]
    public async Task Explicit_endpoint_and_credential_override_provider_defaults()
    {
        using var handler = new LlmTestHandler();
        var factory = LlmClientFactory.CreateDefault(LlmTransports.FromHandler(handler));
        var connection = factory.CreateConnection("anthropic", new LlmCredential(LlmCredentialKind.Header, "key", "custom-key"),
            new Uri("https://gateway.test/"));
        using var lease = factory.CreateChatClient(connection, "test-model");

        await lease.Client.GetResponseAsync("hello", lease.Options);

        var request = handler.Requests.Single();
        request.Uri.Host.Should().Be("gateway.test");
        request.Headers["custom-key"].Should().Be("key");
        request.Headers.Should().NotContainKey("x-api-key").And.NotContainKey("Authorization");
    }

    [Fact]
    public async Task OpenAi_selects_image_and_embedding_protocols_by_operation()
    {
        using var handler = new LlmTestHandler();
        var factory = LlmClientFactory.CreateDefault(LlmTransports.FromHandler(handler));
        var connection = factory.CreateConnection("openai", "key");
#pragma warning disable MEAI001
        using (var images = factory.CreateImageGenerator(connection, new LlmModel("image-model")))
            await images.Generator.GenerateAsync(new ImageGenerationRequest("cat"));
#pragma warning restore MEAI001
        using (var embeddings = factory.CreateEmbeddingGenerator(connection, new LlmModel("embedding-model")))
            await embeddings.Generator.GenerateAsync(["hello"]);

        handler.Requests.Select(request => request.Uri.AbsolutePath)
            .Should().Equal("/v1/images/generations", "/v1/embeddings");
    }

    [Fact]
    public void Unsupported_operations_and_unknown_providers_fail_before_sending()
    {
        using var handler = new LlmTestHandler();
        var factory = LlmClientFactory.CreateDefault(LlmTransports.FromHandler(handler));
        var connection = factory.CreateConnection("deepseek", "key");
        var images = () => factory.CreateImageGenerator(connection, new LlmModel("test-model"));
        var embeddings = () => factory.CreateEmbeddingGenerator(connection, new LlmModel("test-model"));
        var protocol = () => factory.CreateChatClient(connection, new LlmModel("test-model", LlmProtocols.OpenAiResponses));
        var unknown = () => factory.CreateConnection("missing", "key");

        images.Should().Throw<NotSupportedException>();
        embeddings.Should().Throw<NotSupportedException>();
        protocol.Should().Throw<LlmProviderException>();
        unknown.Should().Throw<LlmProviderException>();
        handler.Requests.Should().BeEmpty();
    }

    [Theory]
    [InlineData("openai", "/v1/models", "Authorization")]
    [InlineData("anthropic", "/v1/models", "x-api-key")]
    [InlineData("deepseek", "/models", "Authorization")]
    public async Task Model_discovery_uses_provider_defaults_and_the_shared_pipeline(string provider, string path, string header)
    {
        using var handler = new LlmTestHandler
        {
            Respond = (_, _) => LlmTestHandler.JsonResponse("""
                {"data":[{"id":"model-from-server","name":"Model","context_window":10000,"max_output_tokens":123}],"has_more":false}
                """)
        };
        var factory = LlmClientFactory.CreateDefault(LlmTransports.FromHandler(handler));

        var models = await factory.ListModelsAsync(factory.CreateConnection(provider, "key"));

        var model = models.Should().ContainSingle().Subject;
        model.ModelId.Should().Be("model-from-server");
        model.ContextWindowTokens.Should().Be(10000);
        model.MaxOutputTokens.Should().Be(123);
        handler.Requests.Single().Uri.AbsolutePath.Should().Be(path);
        handler.Requests.Single().Headers.Should().ContainKey(header);
        handler.Disposed.Should().BeFalse();
    }
}
