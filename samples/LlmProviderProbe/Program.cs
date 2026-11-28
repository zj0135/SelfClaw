using Microsoft.Extensions.AI;
using SelfClaw.LlmProvider.Client.Implementations;
using SelfClaw.LlmProvider.Connections.Dtos;
using SelfClaw.LlmProvider.Profiles.Dtos;
using SelfClaw.LlmProvider.Protocols.Dtos;
using SelfClaw.LlmProvider.Transport.Implementations;
using SelfClaw.LlmProvider.Vendors.Implementations;

var vendors = new LlmVendorCatalog().AddFromJson("""
    {
      "vendorId": "demo",
      "displayName": "Demo",
      "defaultEndpoint": "https://demo.invalid/v1/",
      "protocols": { "openai-chat": {} }
    }
    """);
using var handler = new DemoHandler();
var factory = new LlmClientFactory(vendors, LlmTransports.FromHandler(handler));
var connection = new LlmConnection("demo", new Uri("https://demo.invalid/v1/"),
    new LlmCredential(LlmCredentialKind.Bearer, "demo-key"));
using var lease = factory.CreateChatClient(connection, new LlmModel("demo-model", LlmProtocols.OpenAiChat));
await foreach (var update in lease.Client.GetStreamingResponseAsync(
                   [new ChatMessage(ChatRole.User, "Hello")], lease.Options))
{
    Console.Write(update.Text);
}
Console.WriteLine();
