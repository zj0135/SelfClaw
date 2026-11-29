using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.AI;
using SelfClaw.LlmProvider.Client.Implementations;
using SelfClaw.LlmProvider.Parameters.Dtos;
using SelfClaw.LlmProvider.Profiles.Dtos;
using SelfClaw.LlmProvider.Protocols.Dtos;
using SelfClaw.LlmProvider.Transport.Implementations;
using SelfClaw.LlmProvider.Vendors.Dtos;
using SelfClaw.LlmProvider.Providers.Implementations;

namespace SelfClaw.Tests.LlmProvider;

public sealed class LlmProtocolParameterTests
{
    [Theory]
    [InlineData(LlmProtocols.OpenAiChat)]
    [InlineData(LlmProtocols.OpenAiResponses)]
    public async Task 参数表的自定义嵌套字段进入真实SDK请求(string protocol)
    {
        using var handler = new LlmTestHandler();
        var factory = CreateFactory(handler, protocol,
        [
            new("$.store", LlmVendorValueType.Boolean, Value: JsonSerializer.SerializeToElement(false)),
            new("$.vendor.extra", LlmVendorValueType.String, Value: JsonSerializer.SerializeToElement("enabled")),
            new("$.vendor.budget", LlmVendorValueType.Integer, Value: JsonSerializer.SerializeToElement(123)),
            new("$.vendor.factor", LlmVendorValueType.Number, Value: JsonSerializer.SerializeToElement(0.5))
        ]);
        using var lease = factory.CreateChatClient(TestVendors.CreateConnection(),
            new LlmModel("test-model", protocol, Limits: new LlmModelLimits(MaxOutputTokens: 999)));

        await lease.Client.GetResponseAsync([new ChatMessage(ChatRole.User, "hi")], lease.Options);

        using var body = JsonDocument.Parse(handler.Requests.Single().Body ?? throw new InvalidOperationException("Missing body."));
        body.RootElement.GetProperty("store").GetBoolean().Should().BeFalse();
        var vendor = body.RootElement.GetProperty("vendor");
        vendor.GetProperty("extra").GetString().Should().Be("enabled");
        vendor.GetProperty("budget").GetInt32().Should().Be(123);
        vendor.GetProperty("factor").GetDouble().Should().Be(0.5);
        body.RootElement.GetProperty(protocol == LlmProtocols.OpenAiChat ? "max_completion_tokens" : "max_output_tokens")
            .GetInt32().Should().Be(999);
    }

    [Theory]
    [InlineData(LlmProtocols.AnthropicMessages)]
    [InlineData(LlmProtocols.OpenAiImages)]
    [InlineData(LlmProtocols.OpenAiEmbeddings)]
    public void 不支持参数表的协议在发请求前明确拒绝(string protocol)
    {
        using var handler = new LlmTestHandler();
        // 即使本次来源没有值，协议也不能静默接受一个它无法实现的参数声明。
        var factory = CreateFactory(handler, protocol, [new("$.vendor.extra", LlmVendorValueType.String, ["option:missing"])]);
        var connection = TestVendors.CreateConnection();
        var model = new LlmModel("test-model", protocol);
        Action act = () =>
        {
            using IDisposable lease = protocol switch
            {
                LlmProtocols.OpenAiImages => factory.CreateImageGenerator(connection, model),
                LlmProtocols.OpenAiEmbeddings => factory.CreateEmbeddingGenerator(connection, model),
                _ => factory.CreateChatClient(connection, model)
            };
        };

        act.Should().Throw<NotSupportedException>().WithMessage($"*{protocol}*parameter table*");
        handler.Requests.Should().BeEmpty();
    }

    private static LlmClientFactory CreateFactory(LlmTestHandler handler, string protocol, IReadOnlyList<LlmVendorParameter> parameters)
    {
        var vendor = TestVendors.CreateStrict() with
        {
            Protocols = new Dictionary<string, LlmVendorProtocol> { [protocol] = new(parameters) }
        };
        return new LlmClientFactory(new LlmProviderRegistry([new ConfigurableTestProvider(vendor)]), LlmTransports.FromHandler(handler));
    }
}
