using SelfClaw.Core.Interfaces;
using SelfClaw.Core.Options;

namespace SelfClaw.Infrastructure;

/// <summary>
/// Explicit composition options for <see cref="ServiceCollectionExtensions.AddSelfClawInfrastructure(Microsoft.Extensions.DependencyInjection.IServiceCollection, Action{SelfClawInfrastructureOptions})"/>.
/// Eliminates implicit "last registration wins" overrides for host-owned policy sources and
/// allows hosts to require subagent coordination explicitly.
/// </summary>
public sealed class SelfClawInfrastructureOptions
{
    public StoragePaths? StoragePaths { get; set; }

    /// <summary>
    /// When <see langword="true"/> (default, intended for standalone infrastructure usage),
    /// registers Infrastructure's built-in fallback sources via <c>TryAddSingleton</c>.
    /// Full hosts backed by <c>SelfClaw.Application</c> set this to <see langword="false"/>
    /// so missing settings-backed sources fail fast at startup instead of silently falling back.
    /// </summary>
    public bool RegisterDefaultPolicySources { get; set; } = true;

    /// <summary>
    /// When <see langword="true"/>, <c>SubagentCapabilitySource</c> and startup validation
    /// require <see cref="ISubagentTaskCoordinator"/> and <see cref="ISubagentDefinitionCatalog"/>
    /// to be registered instead of silently resolving them as <see langword="null"/>.
    /// </summary>
    public bool RequireSubagentCoordination { get; set; }

    public Func<IServiceProvider, IDirectCompressionPolicySource>? CompressionPolicySourceFactory { get; set; }

    public Func<IServiceProvider, INetworkProxySource>? NetworkProxySourceFactory { get; set; }

    public Func<IServiceProvider, IWorkspaceShellPreferenceSource>? WorkspaceShellPreferenceSourceFactory { get; set; }

    public Func<IServiceProvider, ISubagentTaskCoordinator>? SubagentTaskCoordinatorFactory { get; set; }

    public Func<IServiceProvider, ISubagentDefinitionCatalog>? SubagentDefinitionCatalogFactory { get; set; }
}
