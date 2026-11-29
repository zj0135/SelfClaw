using Microsoft.Extensions.Logging.Abstractions;
using SelfClaw.LlmProvider.Client.Dtos;
using SelfClaw.LlmProvider.Client.Implementations;
using SelfClaw.LlmProvider.Connections.Dtos;
using SelfClaw.LlmProvider.Errors;
using SelfClaw.LlmProvider.Parameters.Implementations;
using SelfClaw.LlmProvider.Profiles.Dtos;
using SelfClaw.LlmProvider.Providers.Abstractions;
using SelfClaw.LlmProvider.Protocols.Dtos;
using SelfClaw.LlmProvider.Protocols.Implementations;
using SelfClaw.LlmProvider.Quirks.Implementations;
using SelfClaw.LlmProvider.Transport.Abstractions;
using SelfClaw.LlmProvider.Transport.Implementations;
using SelfClaw.LlmProvider.Vendors.Dtos;
using SelfClaw.LlmProvider.Vendors.Implementations;

namespace SelfClaw.LlmProvider.Providers.Implementations;

internal sealed class LlmProviderRuntime
{
    private readonly ILlmModelPolicy? _modelPolicy;
    private readonly ILlmModelDiscovery _modelDiscovery;

    internal LlmProviderRuntime(ILlmProvider provider, ILlmTransport transport,
        LlmProtocolRegistry protocols, LlmQuirkRegistry quirks)
    {
        Descriptor = LlmVendorSnapshot.Create(provider.Descriptor);
        var builder = new LlmProviderBuilder(protocols, quirks);
        provider.Configure(builder);
        Protocols = builder.Protocols;
        Pipeline = new LlmHttpPipeline(transport, builder.Quirks);
        _modelPolicy = builder.ModelPolicy;
        _modelDiscovery = builder.ModelDiscovery ?? new DescriptorModelDiscovery(Descriptor);
    }

    internal LlmVendorDescriptor Descriptor { get; }
    internal LlmProtocolRegistry Protocols { get; }
    internal LlmHttpPipeline Pipeline { get; }

    internal LlmProtocolContext CreateContext(LlmConnection connection, LlmModel model,
        LlmRequestOptions options, LlmOperation operation)
    {
        LlmInputValidation.ValidateModel(model);
        var resolved = LlmModelResolver.Resolve(Descriptor, model, operation);
        var prepared = _modelPolicy is null ? resolved : _modelPolicy.Apply(connection, resolved);
        LlmInputValidation.ValidateModel(prepared);
        if (prepared.Protocol != resolved.Protocol)
            throw new LlmProviderException("A model policy cannot change the selected protocol.");
        var protocol = prepared.Protocol ?? throw new LlmProviderException("No protocol was resolved.");
        var logger = options.LoggerFactory?.CreateLogger($"SelfClaw.LlmProvider.{Descriptor.VendorId}.{protocol}")
            ?? NullLogger.Instance;
        var parameters = new LlmOptionResolver(connection, prepared, logger)
            .Resolve(Descriptor.Protocols[protocol].Parameters);
        return new LlmProtocolContext(connection, prepared, Descriptor, options, parameters);
    }

    internal async Task<IReadOnlyList<LlmModelDescriptor>> ListModelsAsync(
        LlmConnection connection, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var client = Pipeline.CreateClient(connection, Descriptor, null);
        return await _modelDiscovery.ListModelsAsync(client, connection, cancellationToken).ConfigureAwait(false);
    }
}
