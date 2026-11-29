using Microsoft.Extensions.AI;
using SelfClaw.LlmProvider.Chat.Implementations;
using SelfClaw.LlmProvider.Client.Abstractions;
using SelfClaw.LlmProvider.Client.Dtos;
using SelfClaw.LlmProvider.Connections.Dtos;
using SelfClaw.LlmProvider.Errors;
using SelfClaw.LlmProvider.Profiles.Dtos;
using SelfClaw.LlmProvider.Providers.Implementations;
using SelfClaw.LlmProvider.Protocols.Abstractions;
using SelfClaw.LlmProvider.Protocols.Dtos;
using SelfClaw.LlmProvider.Protocols.Implementations;
using SelfClaw.LlmProvider.Quirks.Implementations;
using SelfClaw.LlmProvider.Transport.Abstractions;
using SelfClaw.LlmProvider.Transport.Implementations;
using SelfClaw.LlmProvider.Vendors.Dtos;

namespace SelfClaw.LlmProvider.Client.Implementations;

/// <summary>Assembles provider-specific clients while owning HTTP wrappers and preserving shared transports.</summary>
public sealed class LlmClientFactory : ILlmClientFactory
{
    private readonly Dictionary<string, LlmProviderRuntime> _providers;

    public LlmClientFactory(LlmProviderRegistry providers, ILlmTransport? transport = null,
        LlmProtocolRegistry? protocols = null, LlmQuirkRegistry? quirks = null)
    {
        ArgumentNullException.ThrowIfNull(providers);
        var sharedProtocols = protocols ?? LlmProtocolRegistry.CreateDefault();
        var sharedQuirks = quirks ?? LlmQuirkRegistry.CreateDefault();
        _providers = providers.Providers.Select(provider => new LlmProviderRuntime(
                provider, transport ?? LlmTransports.Default, sharedProtocols, sharedQuirks))
            .ToDictionary(provider => provider.Descriptor.VendorId, StringComparer.OrdinalIgnoreCase);
        ProviderDescriptors = Array.AsReadOnly(_providers.Values.Select(provider => provider.Descriptor).ToArray());
    }

    public IReadOnlyList<LlmVendorDescriptor> ProviderDescriptors { get; }

    public static LlmClientFactory CreateDefault(ILlmTransport? transport = null) =>
        new(LlmProviderRegistry.CreateDefault(), transport);

    public LlmConnection CreateConnection(string providerId, string apiKey, Uri? endpoint = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(apiKey);
        var vendor = GetRequiredProvider(providerId).Descriptor;
        return CreateConnection(providerId, new LlmCredential(vendor.AuthKind, apiKey, vendor.AuthName), endpoint);
    }

    public LlmConnection CreateConnection(string providerId, LlmCredential credential, Uri? endpoint = null)
    {
        ArgumentNullException.ThrowIfNull(credential);
        var vendor = GetRequiredProvider(providerId).Descriptor;
        var connection = new LlmConnection(vendor.VendorId, endpoint ?? vendor.DefaultEndpoint, credential);
        LlmInputValidation.ValidateConnection(connection);
        return connection;
    }

    public LlmClientLease CreateChatClient(LlmConnection connection, string modelId, LlmRequestOptions? options = null) =>
        CreateChatClient(connection, new LlmModel(modelId), options);

    public LlmClientLease CreateChatClient(LlmConnection connection, LlmModel model, LlmRequestOptions? options = null)
    {
        var requestOptions = options ?? new LlmRequestOptions();
        var (provider, context, engine) = PrepareRequest(connection, model, requestOptions, LlmOperation.Chat);
        var httpClient = provider.Pipeline.CreateClient(connection, context.Vendor, context.Model.Protocol);
        IChatClient? client = null;
        try
        {
            client = engine.CreateChatClient(context, httpClient);
            if (requestOptions.StreamIdleTimeout is { } idleTimeout)
                client = new IdleGuardingChatClient(client, idleTimeout);
            var chatOptions = engine.CreateChatOptions(context, requestOptions.Tools ?? []);
            return new LlmClientLease(client, chatOptions, httpClient, context.Model);
        }
        catch
        {
            FailedResourceCleanup.Dispose(client);
            FailedResourceCleanup.Dispose(httpClient);
            throw;
        }
    }

    public ChatOptions CreateChatOptions(LlmConnection connection, LlmModel model, LlmRequestOptions? options = null)
    {
        var requestOptions = options ?? new LlmRequestOptions();
        var (_, context, engine) = PrepareRequest(connection, model, requestOptions, LlmOperation.Chat);
        return engine.CreateChatOptions(context, requestOptions.Tools ?? []);
    }

    public LlmImageGeneratorLease CreateImageGenerator(LlmConnection connection, LlmModel model)
    {
        var (provider, context, engine) = PrepareRequest(connection, model, new LlmRequestOptions(), LlmOperation.Images);
        var httpClient = provider.Pipeline.CreateClient(connection, context.Vendor, context.Model.Protocol);
        try
        {
            return new LlmImageGeneratorLease(engine.CreateImageGenerator(context, httpClient), httpClient);
        }
        catch
        {
            FailedResourceCleanup.Dispose(httpClient);
            throw;
        }
    }

    public LlmEmbeddingGeneratorLease CreateEmbeddingGenerator(LlmConnection connection, LlmModel model, int? dimensions = null)
    {
        var (provider, context, engine) = PrepareRequest(connection, model, new LlmRequestOptions(), LlmOperation.Embeddings);
        var httpClient = provider.Pipeline.CreateClient(connection, context.Vendor, context.Model.Protocol);
        try
        {
            var generator = engine.CreateEmbeddingGenerator(context, httpClient, dimensions);
            return new LlmEmbeddingGeneratorLease(generator, httpClient);
        }
        catch
        {
            FailedResourceCleanup.Dispose(httpClient);
            throw;
        }
    }

    public Task<IReadOnlyList<LlmModelDescriptor>> ListModelsAsync(LlmConnection connection, CancellationToken cancellationToken = default)
    {
        LlmInputValidation.ValidateConnection(connection);
        return GetRequiredProvider(connection.VendorId).ListModelsAsync(connection, cancellationToken);
    }

    private (LlmProviderRuntime Provider, LlmProtocolContext Context, ILlmProtocolEngine Engine) PrepareRequest(
        LlmConnection connection, LlmModel model, LlmRequestOptions options, LlmOperation operation)
    {
        LlmInputValidation.ValidateConnection(connection);
        var provider = GetRequiredProvider(connection.VendorId);
        var context = provider.CreateContext(connection, model, options, operation);
        var protocol = context.Model.Protocol ?? throw new LlmProviderException("No protocol was resolved.");
        return (provider, context, provider.Protocols.GetRequired(protocol));
    }

    private LlmProviderRuntime GetRequiredProvider(string providerId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerId);
        return _providers.TryGetValue(providerId, out var provider)
            ? provider
            : throw new LlmProviderException(
                $"No provider is registered for '{providerId}'. Known providers: {string.Join(", ", _providers.Keys)}.");
    }
}
