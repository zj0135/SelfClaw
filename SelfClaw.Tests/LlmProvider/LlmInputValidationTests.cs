using FluentAssertions;
using SelfClaw.LlmProvider.Connections.Dtos;
using SelfClaw.LlmProvider.Profiles.Dtos;

namespace SelfClaw.Tests.LlmProvider;

public sealed class LlmInputValidationTests
{
    [Theory]
    [InlineData(LlmCredentialKind.Header, null)]
    [InlineData(LlmCredentialKind.Header, "")]
    [InlineData(LlmCredentialKind.Query, null)]
    [InlineData((LlmCredentialKind)99, "name")]
    public void 凭据配置无效时工厂在发送前拒绝(LlmCredentialKind kind, string? name)
    {
        using var handler = new LlmTestHandler();
        var factory = TestVendors.CreateFactory(SelfClaw.LlmProvider.Transport.Implementations.LlmTransports.FromHandler(handler));
        var connection = TestVendors.CreateConnection() with { Credential = new LlmCredential(kind, "key", name) };

        var act = () => factory.CreateChatClient(connection, TestVendors.CreateModel());

        act.Should().Throw<ArgumentException>();
        handler.Requests.Should().BeEmpty();
    }

    [Fact]
    public void 旧展示元数据不覆盖调用方给出的输出限制()
    {
        using var handler = new LlmTestHandler();
        var factory = TestVendors.CreateFactory(SelfClaw.LlmProvider.Transport.Implementations.LlmTransports.FromHandler(handler));
        var model = TestVendors.CreateModel(options: new() { ["display.maxOutputTokens"] = 1234, ["max_output_tokens"] = 5678 });

        factory.CreateChatOptions(TestVendors.CreateConnection(), model).MaxOutputTokens.Should().BeNull();
        factory.CreateChatOptions(TestVendors.CreateConnection(), model with { Limits = new LlmModelLimits(MaxOutputTokens: 999) })
            .MaxOutputTokens.Should().Be(999);
    }
}
