using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.AI;
using SelfClaw.LlmProvider.Client.Implementations;
using SelfClaw.LlmProvider.Errors;
using SelfClaw.LlmProvider.Profiles.Dtos;
using SelfClaw.LlmProvider.Providers.Implementations;
using SelfClaw.LlmProvider.Providers.OpenAi;
using SelfClaw.LlmProvider.Protocols.Dtos;
using SelfClaw.LlmProvider.Quirks.Dtos;
using SelfClaw.LlmProvider.Transport.Implementations;
using SelfClaw.LlmProvider.Vendors.Dtos;

namespace SelfClaw.Tests.LlmProvider;

public sealed class ProviderExtensionTests
{
    [Fact]
    public async Task Caller_providers_share_the_builtin_factory_path_and_can_opt_into_reasoning_replay()
    {
        var provider = new ConfigurableTestProvider(new LlmVendorDescriptor(
            "gateway", "Gateway", new Uri("https://gateway.test/v1/"),
            new Dictionary<string, LlmVendorProtocol>
            {
                [LlmProtocols.OpenAiChat] = new(ReplayReasoning: true),
                [LlmProtocols.OpenAiResponses] = new()
            }, Defaults: new(Chat: LlmProtocols.OpenAiChat)));
        using var handler = new LlmTestHandler();
        var registry = LlmProviderRegistry.CreateDefault().With(provider);
        var factory = new LlmClientFactory(registry, LlmTransports.FromHandler(handler));
        using var lease = factory.CreateChatClient(factory.CreateConnection("gateway", "key"), "test-model");

        await lease.Client.GetResponseAsync([
            new ChatMessage(ChatRole.Assistant, [new TextReasoningContent("prior thought"), new TextContent("prior reply")]),
            new ChatMessage(ChatRole.User, "continue")], lease.Options);

        lease.Model.Protocol.Should().Be(LlmProtocols.OpenAiChat);
        handler.Requests.Single().Uri.AbsolutePath.Should().Be("/v1/chat/completions");
        using var body = JsonDocument.Parse(handler.Requests.Single().Body ?? "{}");
        body.RootElement.GetProperty("messages")[0].GetProperty("reasoning_content").GetString().Should().Be("prior thought");
        factory.ProviderDescriptors.Count.Should().Be(4);
    }

    [Fact]
    public async Task Provider_local_engines_and_quirks_do_not_change_other_providers()
    {
        using var handler = new LlmTestHandler();
        var quirk = new TrackingLlmQuirk();
        var descriptor = new OpenAiProvider().Descriptor with
        {
            VendorId = "special", Quirks = [new LlmQuirkRef(quirk.Id)], Defaults = new(Chat: LlmProtocols.OpenAiChat)
        };
        var custom = new ConfigurableTestProvider(descriptor, builder => builder.WithProtocol(new MarkedChatEngine()).WithQuirk(quirk));
        var factory = new LlmClientFactory(LlmProviderRegistry.CreateDefault().With(custom), LlmTransports.FromHandler(handler));

        using (var lease = factory.CreateChatClient(factory.CreateConnection("special", "key"), "test-model"))
            await lease.Client.GetResponseAsync("hello", lease.Options);
        quirk.DisposedHandlers.Should().Be(1);
        using (var lease = factory.CreateChatClient(factory.CreateConnection("openai", "key"), new LlmModel("test-model", LlmProtocols.OpenAiChat)))
            await lease.Client.GetResponseAsync("hello", lease.Options);

        using var special = JsonDocument.Parse(handler.Requests[0].Body ?? "{}");
        special.RootElement.GetProperty("provider_marker").GetString().Should().Be("custom");
        using var standard = JsonDocument.Parse(handler.Requests[1].Body ?? "{}");
        standard.RootElement.TryGetProperty("provider_marker", out _).Should().BeFalse();
        quirk.DisposedHandlers.Should().Be(1);
        handler.Disposed.Should().BeFalse();
    }

    [Fact]
    public async Task Custom_model_discovery_uses_factory_authentication_and_does_not_own_transport()
    {
        using var handler = new LlmTestHandler { Respond = (_, _) => LlmTestHandler.JsonResponse("""{"items":[{"key":"custom-model"}]}""") };
        var quirk = new TrackingLlmQuirk();
        var descriptor = new OpenAiProvider().Descriptor with
        {
            VendorId = "custom-discovery", DefaultEndpoint = new Uri("https://gateway.test/"),
            ModelListing = null, Quirks = [new(quirk.Id)]
        };
        var provider = new ConfigurableTestProvider(descriptor, builder => builder.UseModelDiscovery(new CustomModelDiscovery()).WithQuirk(quirk));
        var factory = new LlmClientFactory(new LlmProviderRegistry([provider]), LlmTransports.FromHandler(handler));

        var models = await factory.ListModelsAsync(factory.CreateConnection("custom-discovery", "key"));

        models.Should().ContainSingle().Which.ModelId.Should().Be("custom-model");
        handler.Requests.Single().Uri.AbsolutePath.Should().Be("/catalog");
        handler.Requests.Single().Headers["Authorization"].Should().Be("Bearer key");
        quirk.DisposedHandlers.Should().Be(1);
        handler.Disposed.Should().BeFalse();
    }

    [Fact]
    public void Ambiguous_custom_defaults_require_a_choice_and_invalid_defaults_are_rejected()
    {
        var descriptor = new OpenAiProvider().Descriptor with { VendorId = "custom", Defaults = null };
        var factory = new LlmClientFactory(new LlmProviderRegistry([new ConfigurableTestProvider(descriptor)]));
        var create = () => factory.CreateChatClient(factory.CreateConnection("custom", "key"), "test-model");
        create.Should().Throw<LlmProviderException>().WithMessage("*multiple*");
        var invalid = () => new LlmProviderRegistry([new ConfigurableTestProvider(
            descriptor with { Defaults = new(Chat: LlmProtocols.OpenAiImages) })]);
        invalid.Should().Throw<LlmProviderException>();
    }

    [Fact]
    public void Registry_replacement_is_explicit_and_factory_metadata_is_a_readonly_snapshot()
    {
        var initial = LlmProviderRegistry.CreateDefault();
        var duplicate = () => new LlmProviderRegistry([new OpenAiProvider(), new OpenAiProvider()]);
        duplicate.Should().Throw<LlmProviderException>();
        var protocols = new Dictionary<string, LlmVendorProtocol> { [LlmProtocols.OpenAiChat] = new() };
        var custom = new ConfigurableTestProvider(new OpenAiProvider().Descriptor with
        {
            DefaultEndpoint = new Uri("https://override.test/"), Protocols = protocols,
            Defaults = new(Chat: LlmProtocols.OpenAiChat)
        });
        var replaced = initial.With(custom);
        var factory = new LlmClientFactory(replaced);
        protocols.Clear();

        initial.GetRequired("openai").Descriptor.DefaultEndpoint.Host.Should().Be("api.openai.com");
        replaced.GetRequired("OPENAI").Descriptor.DefaultEndpoint.Host.Should().Be("override.test");
        var metadata = factory.ProviderDescriptors.Single(provider => provider.VendorId == "openai");
        metadata.Protocols.Should().ContainKey(LlmProtocols.OpenAiChat);
        var edit = () => ((IList<LlmVendorDescriptor>)factory.ProviderDescriptors)[0] = metadata;
        edit.Should().Throw<NotSupportedException>();
        using var lease = factory.CreateChatClient(factory.CreateConnection("openai", "key"), "test-model");
        lease.Model.Protocol.Should().Be(LlmProtocols.OpenAiChat);
    }
}
