using SelfClaw.LlmProvider.Parameters.Dtos;
using SelfClaw.LlmProvider.Providers.Abstractions;
using SelfClaw.LlmProvider.Protocols.Dtos;
using SelfClaw.LlmProvider.Vendors.Dtos;
using SelfClaw.LlmProvider.Vendors.Implementations;

namespace SelfClaw.LlmProvider.Providers.OpenAi;

public sealed class OpenAiProvider : ILlmProvider
{
    private static readonly LlmVendorDescriptor Definition = LlmVendorSnapshot.Create(new(
        "openai", "OpenAI", new Uri("https://api.openai.com/v1/"),
        new Dictionary<string, LlmVendorProtocol>
        {
            [LlmProtocols.OpenAiChat] = new(
            [
                new("$.reasoning_effort", LlmVendorValueType.String, ["reasoning.effort", "option:reasoning_effort"]),
                new("$.parallel_tool_calls", LlmVendorValueType.Boolean, ["option:parallel_tool_calls"]),
                new("$.store", LlmVendorValueType.Boolean, ["option:store"])
            ]),
            [LlmProtocols.OpenAiResponses] = new(
            [
                new("$.reasoning.effort", LlmVendorValueType.String, ["reasoning.effort", "option:reasoning_effort"]),
                new("$.reasoning.summary", LlmVendorValueType.String, ["option:reasoning.summary"]),
                new("$.parallel_tool_calls", LlmVendorValueType.Boolean, ["option:parallel_tool_calls"]),
                new("$.store", LlmVendorValueType.Boolean, ["option:store"])
            ]),
            [LlmProtocols.OpenAiImages] = new(),
            [LlmProtocols.OpenAiEmbeddings] = new()
        },
        ModelListing: new(),
        Defaults: new(LlmProtocols.OpenAiResponses, LlmProtocols.OpenAiImages, LlmProtocols.OpenAiEmbeddings)));

    public LlmVendorDescriptor Descriptor => Definition;
}
