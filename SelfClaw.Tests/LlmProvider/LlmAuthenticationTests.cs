using FluentAssertions;
using Microsoft.Extensions.AI;
using SelfClaw.LlmProvider.Client.Implementations;
using SelfClaw.LlmProvider.Connections.Dtos;
using SelfClaw.LlmProvider.Profiles.Dtos;
using SelfClaw.LlmProvider.Protocols.Dtos;
using SelfClaw.LlmProvider.Quirks.Dtos;
using SelfClaw.LlmProvider.Transport.Implementations;
using SelfClaw.LlmProvider.Vendors.Dtos;
using SelfClaw.LlmProvider.Providers.Implementations;

namespace SelfClaw.Tests.LlmProvider;

#pragma warning disable MEAI001

public sealed class LlmAuthenticationTests
{
    private const string Secret = "test+/=& key";

    public static IEnumerable<object[]> AuthenticationCases =>
        new[] { LlmProtocols.OpenAiChat, LlmProtocols.OpenAiResponses, LlmProtocols.AnthropicMessages,
            LlmProtocols.OpenAiImages, LlmProtocols.OpenAiEmbeddings, "openai-models", "anthropic-models" }
        .SelectMany(protocol => Enum.GetValues<LlmCredentialKind>().Select(kind => new object[] { protocol, kind }));

    [Theory]
    [MemberData(nameof(AuthenticationCases))]
    public async Task 每种操作都使用连接声明的认证方式(string protocol, LlmCredentialKind kind)
    {
        using var handler = new LlmTestHandler();
        var factory = CreateFactory(handler, protocol);
        var connection = new LlmConnection("test", new Uri("https://api.test/v1/"), new LlmCredential(kind, Secret, "api-key"));

        await SendAsync(factory, connection, protocol);

        var request = handler.Requests.Should().ContainSingle().Subject;
        request.Headers.ContainsKey("Authorization").Should().Be(kind == LlmCredentialKind.Bearer);
        request.Headers.ContainsKey("api-key").Should().Be(kind == LlmCredentialKind.Header);
        request.Headers.Should().NotContainKey("x-api-key");
        if (kind == LlmCredentialKind.Bearer) request.Headers["Authorization"].Should().Be($"Bearer {Secret}");
        if (kind == LlmCredentialKind.Header) request.Headers["api-key"].Should().Be(Secret);
        request.Uri.Query.Contains($"api-key={Uri.EscapeDataString(Secret)}").Should().Be(kind == LlmCredentialKind.Query);
        request.Uri.Query.Should().NotContain("after_id");
    }

    [Fact]
    public async Task 查询认证保留原查询和分页且每页只写一次密钥()
    {
        using var handler = new LlmTestHandler
        {
            Respond = (_, count) => LlmTestHandler.JsonResponse(count == 1
                ? """{"data":[{"id":"one"}],"has_more":true,"last_id":"cursor+/="}"""
                : """{"data":[{"id":"two"}],"has_more":false}""")
        };
        var factory = CreateFactory(handler, "anthropic-models");
        var connection = new LlmConnection("test", new Uri("https://api.test/v1/?region=west&api-key=old"),
            new LlmCredential(LlmCredentialKind.Query, Secret, "api-key"));

        var models = await factory.ListModelsAsync(connection);

        models.Select(model => model.ModelId).Should().Equal("one", "two");
        handler.Requests.Should().HaveCount(2);
        foreach (var request in handler.Requests)
        {
            request.Uri.AbsolutePath.Should().Be("/v1/models");
            request.Uri.Query.Should().Contain("region=west").And.Contain("limit=100").And.NotContain("old");
            request.Uri.Query.Split("api-key=").Should().HaveCount(2);
        }
        handler.Requests[1].Uri.Query.Should().Contain($"after_id={Uri.EscapeDataString("cursor+/=")}");
    }

    [Fact]
    public async Task 显式header_auth覆盖默认认证而非叠加认证头()
    {
        using var handler = new LlmTestHandler();
        var factory = CreateFactory(handler, LlmProtocols.OpenAiChat,
            [new LlmQuirkRef("header-auth", new Dictionary<string, string> { ["header"] = "api-key" })]);
        await SendAsync(factory, new LlmConnection("test", new Uri("https://api.test/v1/"),
            new LlmCredential(LlmCredentialKind.Bearer, Secret)), LlmProtocols.OpenAiChat);

        var headers = handler.Requests.Single().Headers;
        headers.Should().NotContainKey("Authorization").And.NotContainKey("x-api-key");
        headers["api-key"].Should().Be(Secret);
    }

    private static LlmClientFactory CreateFactory(LlmTestHandler handler, string protocol, IReadOnlyList<LlmQuirkRef>? quirks = null)
    {
        var vendor = new LlmVendorDescriptor("test", "Test", new Uri("https://api.test/v1/"),
            LlmProtocols.BuiltIn.ToDictionary(id => id, _ => new LlmVendorProtocol()),
            ModelListing: new LlmVendorModelListing(protocol == "anthropic-models" ? "anthropic" : "openai"), Quirks: quirks);
        return new LlmClientFactory(new LlmProviderRegistry([new ConfigurableTestProvider(vendor)]), LlmTransports.FromHandler(handler));
    }

    private static async Task SendAsync(LlmClientFactory factory, LlmConnection connection, string protocol)
    {
        var model = new LlmModel("test-model", protocol);
        switch (protocol)
        {
            case "openai-models" or "anthropic-models":
                await factory.ListModelsAsync(connection);
                break;
            case LlmProtocols.OpenAiImages:
                using (var lease = factory.CreateImageGenerator(connection, model))
                    await lease.Generator.GenerateAsync(new ImageGenerationRequest("cat"));
                break;
            case LlmProtocols.OpenAiEmbeddings:
                using (var lease = factory.CreateEmbeddingGenerator(connection, model))
                    await lease.Generator.GenerateAsync(["hi"]);
                break;
            default:
                using (var lease = factory.CreateChatClient(connection, model))
                    await lease.Client.GetResponseAsync([new ChatMessage(ChatRole.User, "hi")], lease.Options);
                break;
        }
    }
}
