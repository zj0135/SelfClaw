using FluentAssertions;
using SelfClaw.LlmProvider.Client.Implementations;
using SelfClaw.LlmProvider.Connections.Dtos;
using SelfClaw.LlmProvider.Errors;
using SelfClaw.LlmProvider.Providers.Implementations;
using SelfClaw.LlmProvider.Protocols.Dtos;
using SelfClaw.LlmProvider.Vendors.Dtos;

namespace SelfClaw.Tests.LlmProvider;

public sealed class ProviderRegistrationTests
{
    [Fact]
    public void Empty_registry_and_factory_reject_unknown_providers()
    {
        var registry = new LlmProviderRegistry([]);
        var factory = new LlmClientFactory(registry);

        var lookup = () => registry.GetRequired("openai");
        var create = () => factory.CreateConnection("openai", "key");

        factory.ProviderDescriptors.Should().BeEmpty();
        lookup.Should().Throw<LlmProviderException>().WithMessage("*No provider is registered*openai*");
        create.Should().Throw<LlmProviderException>().WithMessage("*No provider is registered*openai*");
    }

    [Fact]
    public void Unknown_provider_error_lists_registered_ids()
    {
        var lookup = () => TestVendors.CreateRegistry().GetRequired("missing");
        lookup.Should().Throw<LlmProviderException>().WithMessage($"*missing*{TestVendors.Strict}*{TestVendors.Gateway}*");
    }

    [Fact]
    public void Provider_without_protocols_is_rejected_at_registration()
    {
        var descriptor = TestVendors.CreateStrict() with { Protocols = new Dictionary<string, LlmVendorProtocol>() };
        var register = () => new LlmProviderRegistry([new ConfigurableTestProvider(descriptor)]);
        register.Should().Throw<LlmProviderException>().WithMessage("*at least one protocol*");
    }

    [Theory]
    [InlineData("relative/path")]
    [InlineData("file:///C:/models")]
    public void Provider_endpoint_must_be_absolute_http(string endpoint)
    {
        var descriptor = TestVendors.CreateStrict() with { DefaultEndpoint = new Uri(endpoint, UriKind.RelativeOrAbsolute) };
        var register = () => new LlmProviderRegistry([new ConfigurableTestProvider(descriptor)]);
        register.Should().Throw<LlmProviderException>().WithMessage("*DefaultEndpoint*");
    }

    [Theory]
    [InlineData(LlmCredentialKind.Header)]
    [InlineData(LlmCredentialKind.Query)]
    public void Named_authentication_requires_a_name(LlmCredentialKind kind)
    {
        var descriptor = TestVendors.CreateStrict() with { AuthKind = kind, AuthName = null };
        var register = () => new LlmProviderRegistry([new ConfigurableTestProvider(descriptor)]);
        register.Should().Throw<LlmProviderException>().WithMessage("*requires an auth name*");
    }

    [Fact]
    public void Factory_revalidates_descriptors_after_registration()
    {
        var protocols = new Dictionary<string, LlmVendorProtocol> { [LlmProtocols.OpenAiChat] = new() };
        var registry = new LlmProviderRegistry([new ConfigurableTestProvider(TestVendors.CreateStrict() with { Protocols = protocols })]);
        protocols.Clear();

        var create = () => new LlmClientFactory(registry);

        create.Should().Throw<LlmProviderException>().WithMessage("*at least one protocol*");
    }
}
