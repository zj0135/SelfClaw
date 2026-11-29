using SelfClaw.LlmProvider.Parameters.Dtos;
using SelfClaw.LlmProvider.Providers.Abstractions;
using SelfClaw.LlmProvider.Providers.Implementations;
using SelfClaw.LlmProvider.Protocols.Dtos;
using SelfClaw.LlmProvider.Protocols.OpenAiChat;
using SelfClaw.LlmProvider.Vendors.Dtos;
using SelfClaw.LlmProvider.Vendors.Implementations;

namespace SelfClaw.LlmProvider.Providers.DeepSeek;

/// <summary>DeepSeek's Chat Completions integration. Additional API formats require separate verification.</summary>
public sealed class DeepSeekProvider : ILlmProvider
{
    private static readonly LlmVendorDescriptor Definition = LlmVendorSnapshot.Create(new(
        "deepseek", "DeepSeek", new Uri("https://api.deepseek.com/"),
        new Dictionary<string, LlmVendorProtocol>
        {
            [LlmProtocols.OpenAiChat] = new(
            [
                new("$.thinking.type", LlmVendorValueType.String, ["option:thinking.type"]),
                new("$.reasoning_effort", LlmVendorValueType.String, ["reasoning.effort"])
            ], ReplayReasoning: true)
        },
        ModelListing: new(),
        Defaults: new(Chat: LlmProtocols.OpenAiChat)));

    public LlmVendorDescriptor Descriptor => Definition;

    public void Configure(LlmProviderBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.WithProtocol(new OpenAiChatEngine(useLegacyOutputTokenLimit: true))
            .UseModelPolicy(new DeepSeekRequestPolicy());
    }
}
