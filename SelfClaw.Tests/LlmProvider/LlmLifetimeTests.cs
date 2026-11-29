using FluentAssertions;
using Microsoft.Extensions.AI;
using SelfClaw.LlmProvider.Client.Implementations;
using SelfClaw.LlmProvider.Errors;
using SelfClaw.LlmProvider.Profiles.Dtos;
using SelfClaw.LlmProvider.Protocols.Dtos;
using SelfClaw.LlmProvider.Protocols.Implementations;
using SelfClaw.LlmProvider.Quirks.Dtos;
using SelfClaw.LlmProvider.Quirks.Implementations;
using SelfClaw.LlmProvider.Transport.Implementations;
using SelfClaw.LlmProvider.Vendors.Dtos;
using SelfClaw.LlmProvider.Providers.Implementations;

namespace SelfClaw.Tests.LlmProvider;

public sealed class LlmLifetimeTests
{
    [Fact]
    public async Task 租约释放包装链但同一个共享出口仍可用于下一次请求()
    {
        using var handler = new LlmTestHandler();
        var quirk = new TrackingLlmQuirk();
        var factory = CreateFactory(handler, quirk);
        var connection = TestVendors.CreateConnection();
        var model = TestVendors.CreateModel();

        for (var index = 0; index < 2; index++)
        {
            var lease = factory.CreateChatClient(connection, model);
            await lease.Client.GetResponseAsync([new ChatMessage(ChatRole.User, "hi")], lease.Options);
            lease.Dispose();
            lease.Dispose();
            quirk.DisposedHandlers.Should().Be(index + 1);
            handler.Disposed.Should().BeFalse();
        }
        handler.Requests.Should().HaveCount(2);
    }

    [Fact]
    public void 后续quirk解析失败会释放已构造的链()
    {
        using var handler = new LlmTestHandler();
        var quirk = new TrackingLlmQuirk();
        var factory = CreateFactory(handler, quirk, missingQuirk: true);

        var act = () => factory.CreateChatClient(TestVendors.CreateConnection(), TestVendors.CreateModel());

        act.Should().Throw<LlmProviderException>().WithMessage("*missing*");
        quirk.DisposedHandlers.Should().Be(1);
        handler.Disposed.Should().BeFalse();
    }

    [Fact]
    public void HttpClient配置失败会释放包装链()
    {
        using var handler = new LlmTestHandler();
        var quirk = new TrackingLlmQuirk();
        var factory = CreateFactory(handler, quirk);
        var connection = TestVendors.CreateConnection() with { Timeout = TimeSpan.FromMilliseconds(-2) };

        var act = () => factory.CreateChatClient(connection, TestVendors.CreateModel());

        act.Should().Throw<ArgumentOutOfRangeException>();
        quirk.DisposedHandlers.Should().Be(1);
        handler.Disposed.Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void 选项失败会释放客户端和包装链且保留原始异常(bool throwOnDispose)
    {
        using var handler = new LlmTestHandler();
        var quirk = new TrackingLlmQuirk();
        var engine = new FailingLlmOptionsEngine { ThrowOnDispose = throwOnDispose };
        var factory = CreateFactory(handler, quirk, engine);

        var act = () => factory.CreateChatClient(TestVendors.CreateConnection(), new LlmModel("test-model", engine.Protocol));

        act.Should().Throw<InvalidOperationException>().WithMessage("options failed");
        engine.ClientDisposed.Should().BeTrue();
        quirk.DisposedHandlers.Should().Be(1);
        handler.Disposed.Should().BeFalse();
    }

    private static LlmClientFactory CreateFactory(LlmTestHandler handler, TrackingLlmQuirk quirk,
        FailingLlmOptionsEngine? engine = null, bool missingQuirk = false)
    {
        var vendor = TestVendors.CreateStrict() with
        {
            Quirks = missingQuirk ? [new(quirk.Id), new("missing")] : [new(quirk.Id)]
        };
        if (engine is not null)
            vendor = vendor with { Protocols = new Dictionary<string, LlmVendorProtocol> { [engine.Protocol] = new() } };
        return new LlmClientFactory(new LlmProviderRegistry([new ConfigurableTestProvider(vendor)]), LlmTransports.FromHandler(handler),
            protocols: engine is null ? null : LlmProtocolRegistry.CreateDefault().With(engine),
            quirks: LlmQuirkRegistry.CreateDefault().With(quirk));
    }
}
