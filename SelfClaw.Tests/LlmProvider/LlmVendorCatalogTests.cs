using System.Reflection;
using SelfClaw.LlmProvider.Chat.Dtos;
using SelfClaw.LlmProvider.Chat.Implementations;
using SelfClaw.LlmProvider.Client.Abstractions;
using SelfClaw.LlmProvider.Client.Dtos;
using SelfClaw.LlmProvider.Client.Implementations;
using SelfClaw.LlmProvider.Parameters.Dtos;
using SelfClaw.LlmProvider.Parameters.Implementations;
using SelfClaw.LlmProvider.Profiles.Dtos;
using SelfClaw.LlmProvider.Profiles.Implementations;
using SelfClaw.LlmProvider.Protocols.Abstractions;
using SelfClaw.LlmProvider.Protocols.Dtos;
using SelfClaw.LlmProvider.Protocols.Implementations;
using SelfClaw.LlmProvider.Quirks.Abstractions;
using SelfClaw.LlmProvider.Quirks.Implementations;
using SelfClaw.LlmProvider.Transport.Implementations;
using SelfClaw.LlmProvider.Vendors.Dtos;
using SelfClaw.LlmProvider.Vendors.Implementations;
using SelfClaw.LlmProvider.Errors;
using FluentAssertions;

namespace SelfClaw.Tests.LlmProvider;

public sealed class LlmVendorCatalogTests
{
    [Fact]
    public void 空目录解析厂商时报可读错误并指出怎么加()
    {
        var act = () => new LlmVendorCatalog().GetRequired("openai");
        act.Should().Throw<LlmVendorCatalogException>()
            .WithMessage("*No vendor is registered*");
    }

    [Fact]
    public void 未知厂商列出已知厂商()
    {
        var act = () => TestVendors.CreateCatalog().GetRequired("nope");
        act.Should().Throw<LlmVendorCatalogException>()
            .WithMessage($"*nope*{TestVendors.Strict}*");
    }

    [Fact]
    public void 以代码加入的厂商可以解析()
    {
        TestVendors.CreateCatalog().GetRequired(TestVendors.Gateway).DisplayName.Should().Be("Gateway");
    }

    [Fact]
    public void 同名厂商后来者覆盖()
    {
        var catalog = TestVendors.CreateCatalog().AddFromJson("""
            {
              "vendorId": "test-strict",
              "displayName": "Overridden",
              "defaultEndpoint": "https://override.test/v1/",
              "protocols": { "openai-chat": {} }
            }
            """);

        catalog.GetRequired(TestVendors.Strict).DisplayName.Should().Be("Overridden");
        catalog.GetRequired(TestVendors.Strict).Protocols.Keys.Should().Equal(LlmProtocols.OpenAiChat);
    }

    [Fact]
    public void 描述符必须声明至少一个协议()
    {
        var act = () => new LlmVendorCatalog().AddFromJson("""
            { "vendorId": "broken", "displayName": "Broken",
              "defaultEndpoint": "https://broken.test/", "protocols": {} }
            """);
        act.Should().Throw<LlmVendorCatalogException>().WithMessage("*at least one protocol*");
    }

    [Fact]
    public void 描述符必须有绝对端点()
    {
        var act = () => new LlmVendorCatalog().AddFromJson("""
            { "vendorId": "broken", "displayName": "Broken",
              "defaultEndpoint": "not-a-uri", "protocols": { "openai-chat": {} } }
            """);
        act.Should().Throw<LlmVendorCatalogException>().WithMessage("*defaultEndpoint*");
    }

    [Fact]
    public void 目录不存在时保持为空而不是报错()
    {
        var catalog = new LlmVendorCatalog().AddFromDirectory(Path.Combine(Path.GetTempPath(), "no-such-vendors"));
        catalog.Count.Should().Be(0);
    }
}
