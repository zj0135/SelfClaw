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

public sealed class LlmImageToolCapabilityTests
{
    [Fact]
    public void 未声明多模态时不受理工具结果图片()
    {
        var capability = LlmImageToolCapabilities.Resolve(
            TestVendors.CreateModel(
                limits: new LlmModelLimits(IsMultimodal: false)));

        capability.Delivery.Should().Be(LlmImageToolDelivery.Unsupported);
        capability.UnavailableReason.Should().NotBeNull();
    }

    [Theory]
    [InlineData(LlmProtocols.AnthropicMessages, LlmImageToolDelivery.Native)]
    [InlineData(LlmProtocols.OpenAiResponses, LlmImageToolDelivery.Native)]
    [InlineData(LlmProtocols.OpenAiChat, LlmImageToolDelivery.FollowUpUserMessage)]
    public void 协议决定图片投递形状(string protocol, LlmImageToolDelivery expected)
    {
        var capability = LlmImageToolCapabilities.Resolve(
            TestVendors.CreateModel(
                protocol: protocol,
                limits: new LlmModelLimits(IsMultimodal: true)));

        capability.Delivery.Should().Be(expected);
    }

    [Fact]
    public void 未验证的协议保持不支持()
    {
        LlmImageToolCapabilities.Resolve(
                TestVendors.CreateModel(
                    protocol: LlmProtocols.OpenAiImages,
                    limits: new LlmModelLimits(IsMultimodal: true)))
            .Delivery.Should().Be(LlmImageToolDelivery.Unsupported);
    }
}
