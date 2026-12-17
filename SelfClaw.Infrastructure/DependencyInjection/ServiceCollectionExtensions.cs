using SelfClaw.Infrastructure.Agents.Direct.Abstractions;
using SelfClaw.Infrastructure.Agents.Direct.Context;
using SelfClaw.Infrastructure.Agents.Direct.Capabilities;
using SelfClaw.Infrastructure.Agents.Direct;
using SelfClaw.Infrastructure.Agents.Direct.Tools;
using SelfClaw.Core.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using SelfClaw.Core.Interfaces;
using SelfClaw.Infrastructure.Agents.Conversations;
using SelfClaw.Infrastructure.Agents.Runtime;
using SelfClaw.Infrastructure.AiProviders;
using SelfClaw.Infrastructure.AiProviders.Abstractions;
using SelfClaw.Infrastructure.AiProviders.Anthropic;
using SelfClaw.Infrastructure.AiProviders.Http;
using SelfClaw.Infrastructure.AiProviders.Models;
using SelfClaw.Infrastructure.AiProviders.OpenAi;
using SelfClaw.Infrastructure.Data.Sqlite;
using SelfClaw.Infrastructure.Data.Sqlite.Repositories;
using SelfClaw.Infrastructure.Extensions;
using SelfClaw.Infrastructure.Extensions.Discovery;
using SelfClaw.Infrastructure.Extensions.Models;
using SelfClaw.Infrastructure.Extensions.Skills;
using SelfClaw.Infrastructure.Extensions.Abstractions;
using SelfClaw.Infrastructure.Extensions.Mcp;
using SelfClaw.Infrastructure.Extensions.Plugins;
using SelfClaw.Core.Options;
using SelfClaw.Infrastructure.Git;
using SelfClaw.Infrastructure.Network;
using SelfClaw.Infrastructure.Processes;
using SelfClaw.Infrastructure.Tools.Workspace;
using SelfClaw.Infrastructure.Agents.Runtime.Abstractions;
using SelfClaw.Infrastructure.Agents.Subagents.Persistence;
using SelfClaw.Infrastructure.Agents.Subagents.Runtime;
using SelfClaw.Infrastructure.Attachments;
using SelfClaw.Infrastructure.Automation;
using SelfClaw.Infrastructure.DependencyInjection;
using SelfClaw.Infrastructure.ImageGeneration;

namespace SelfClaw.Infrastructure;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddSelfClawInfrastructure(
        this IServiceCollection services,
        StoragePaths? storagePaths = null)
        => services.AddSelfClawInfrastructure(options => options.StoragePaths = storagePaths);

    public static IServiceCollection AddSelfClawInfrastructure(
        this IServiceCollection services,
        Action<SelfClawInfrastructureOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);

        var options = new SelfClawInfrastructureOptions();
        configure(options);
        var storagePaths = options.StoragePaths ?? StoragePathDefaults.CreateDefault();

        services.Replace(ServiceDescriptor.Singleton(new InfrastructureCompositionExpectation(
            RejectDefaultPolicySources: !options.RegisterDefaultPolicySources,
            RequireSubagentCoordination: options.RequireSubagentCoordination)));

        services.TryAddSingleton<ISystemProxyReader>(NullSystemProxyReader.Instance);
        services.TryAddSingleton<IProcessJobFactory>(NullProcessJobFactory.Instance);
        services.TryAddSingleton<IShellExecutableLocator>(NullShellExecutableLocator.Instance);
        services.AddSingleton(storagePaths);
        services.AddSingleton<SqliteDatabase>();
        services.AddSingleton<SqliteConversationRepository>();
        services.AddSingleton<IConversationRepository>(serviceProvider =>
            serviceProvider.GetRequiredService<SqliteConversationRepository>());
        services.AddSingleton<IConversationTurnRepository, SqliteConversationTurnRepository>();
        services.AddSingleton<IConversationCompactionRepository, SqliteConversationCompactionRepository>();
        services.AddSingleton<AttachmentStore>();
        services.AddSingleton<IAttachmentStore>(serviceProvider =>
            serviceProvider.GetRequiredService<AttachmentStore>());
        services.AddSingleton<AttachmentContentReader>();
        services.AddSingleton<IAttachmentContentReader>(serviceProvider =>
            serviceProvider.GetRequiredService<AttachmentContentReader>());
        services.AddSingleton<SqliteConversationInputRepository>();
        services.AddSingleton<IConversationInputRepository>(serviceProvider =>
            serviceProvider.GetRequiredService<SqliteConversationInputRepository>());
        services.AddSingleton<IConversationInputSteeringStore>(serviceProvider =>
            serviceProvider.GetRequiredService<SqliteConversationInputRepository>());
        services.AddSingleton<IConversationInputStore>(serviceProvider =>
            serviceProvider.GetRequiredService<SqliteConversationInputRepository>());
        services.AddSingleton<IConversationInputUpdateStore>(serviceProvider =>
            serviceProvider.GetRequiredService<SqliteConversationInputRepository>());
        services.AddSingleton<IConversationInputSchedulerStore>(serviceProvider =>
            serviceProvider.GetRequiredService<SqliteConversationInputRepository>());
        services.AddSingleton<SqliteStartupRecovery>();
        services.AddSingleton<AutomationStartupRecovery>();
        services.AddSingleton<IAutomationStartupRecovery>(serviceProvider =>
            serviceProvider.GetRequiredService<AutomationStartupRecovery>());
        services.AddSingleton<IAutomationScheduleCalculator>(new AutomationScheduleCalculator(TimeZoneInfo.Local));
        services.AddSingleton<SqliteAutomationTaskRepository>();
        services.AddSingleton<IAutomationTaskStore>(serviceProvider =>
            serviceProvider.GetRequiredService<SqliteAutomationTaskRepository>());
        services.AddSingleton<SqliteAutomationRunRepository>();
        services.AddSingleton<IAutomationRunStore>(serviceProvider =>
            serviceProvider.GetRequiredService<SqliteAutomationRunRepository>());
        services.AddSingleton<IAutomationRunAttemptStore>(serviceProvider =>
            serviceProvider.GetRequiredService<SqliteAutomationRunRepository>());
        services.AddSingleton<IUsageStatisticsReader, SqliteUsageStatisticsReader>();
        services.AddSingleton<IUsageOverviewReader, SqliteUsageOverviewReader>();
        services.AddSingleton<SqliteWorkspaceRepository>();
        services.AddSingleton<IWorkspaceRootRepository>(serviceProvider => serviceProvider.GetRequiredService<SqliteWorkspaceRepository>());
        services.AddSingleton<IGitWorkspaceStore>(serviceProvider =>
            serviceProvider.GetRequiredService<SqliteWorkspaceRepository>());
        services.AddSingleton<GitCommandRunner>();
        services.AddSingleton<GitWorkspaceService>();
        services.AddSingleton<IGitWorkspaceQuery>(serviceProvider =>
            serviceProvider.GetRequiredService<GitWorkspaceService>());
        services.AddSingleton<IGitWorkspaceManager>(serviceProvider =>
            serviceProvider.GetRequiredService<GitWorkspaceService>());
        services.AddSingleton<IGitMergeManager, GitMergeService>();
        services.AddSingleton<IGitDiffQuery, GitDiffService>();
        services.AddSingleton<SubagentCompletionEnvelopeFactory>();
        services.AddSingleton<ISubagentTaskPreflight, SubagentTaskPreflight>();
        services.AddSingleton<ISubagentStateChangeNotifier, SubagentStateChangeNotifier>();
        services.AddSingleton<SqliteSubagentTaskRepository>();
        services.AddSingleton<ISubagentTaskStore>(serviceProvider =>
            serviceProvider.GetRequiredService<SqliteSubagentTaskRepository>());
        services.AddSingleton<ISubagentTaskExecutionStore>(serviceProvider =>
            serviceProvider.GetRequiredService<SqliteSubagentTaskRepository>());
        services.AddSingleton<SqliteSubagentDeliveryRepository>();
        services.AddSingleton<ISubagentActivityReader, SqliteSubagentActivityReader>();
        services.AddSingleton<ISubagentDeliveryStore>(serviceProvider =>
            serviceProvider.GetRequiredService<SqliteSubagentDeliveryRepository>());
        services.AddSingleton<SqliteAiProviderRepository>();
        services.AddSingleton<IAiProviderRepository>(provider => provider.GetRequiredService<SqliteAiProviderRepository>());
        services.AddSingleton<IAiModelConfigurationRepository>(provider => provider.GetRequiredService<SqliteAiProviderRepository>());
        services.AddSingleton<SqliteExtensionRepository>();
        services.AddSingleton<IExtensionPackageRepository>(serviceProvider =>
            serviceProvider.GetRequiredService<SqliteExtensionRepository>());
        services.AddSingleton<IMcpServerRepository>(serviceProvider =>
            serviceProvider.GetRequiredService<SqliteExtensionRepository>());
        services.AddSingleton(new ExtensionPackageLimits(
            100L * 1024 * 1024,
            300L * 1024 * 1024,
            5000,
            50L * 1024 * 1024,
            256L * 1024));
        services.AddSingleton<SkillPackageReader>();
        services.AddSingleton<PluginManifestReader>();
        services.AddSingleton<PluginVersionLeaseManager>();
        services.AddSingleton<IPluginVersionLeaseManager>(serviceProvider =>
            serviceProvider.GetRequiredService<PluginVersionLeaseManager>());
        services.AddSingleton<SkillTokenParser>();
        services.AddSingleton<ISkillTokenDetector>(serviceProvider =>
            serviceProvider.GetRequiredService<SkillTokenParser>());
        services.AddSingleton<SkillRuntimeToolset>();
        services.AddSingleton(serviceProvider => new SkillScriptRunner(
            processJobFactory: serviceProvider.GetRequiredService<IProcessJobFactory>()));
        services.AddSingleton<McpToolAdapter>();
        services.AddSingleton<PluginContributionService>();
        services.AddSingleton<ExtensionStateChangeNotifier>();
        services.AddSingleton<IExtensionStateChangeNotifier>(serviceProvider =>
            serviceProvider.GetRequiredService<ExtensionStateChangeNotifier>());
        services.AddSingleton<ExtensionPackageInstaller>();
        services.AddSingleton<ExtensionCatalog>();
        services.AddSingleton<UserSkillDiscoveryService>(serviceProvider =>
            new UserSkillDiscoveryService(
                UserSkillDiscoveryService.DefaultUserSkillsRoot,
                serviceProvider.GetRequiredService<IExtensionPackageRepository>(),
                serviceProvider.GetRequiredService<SkillPackageReader>(),
                serviceProvider.GetRequiredService<ILogger<UserSkillDiscoveryService>>()));
        services.AddSingleton<McpConfigurationResolver>();
        services.AddSingleton(serviceProvider => new McpTransportFactory(
            serviceProvider.GetService<ILoggerFactory>(),
            serviceProvider.GetRequiredService<INetworkProxySource>(),
            serviceProvider.GetRequiredService<ISystemProxyReader>()));
        services.AddSingleton<IMcpClientConnectionFactory, SdkMcpClientConnectionFactory>();
        services.AddSingleton<McpClientManager>();
        services.AddSingleton<IMcpClientManager>(serviceProvider =>
            serviceProvider.GetRequiredService<McpClientManager>());
        services.AddSingleton<IExtensionSettingsService, ExtensionSettingsService>();
        services.AddSingleton(serviceProvider => new DirectContextCompressor(
            serviceProvider.GetRequiredService<IAiChatClientFactory>(),
            serviceProvider.GetRequiredService<IAiModelCatalog>(),
            serviceProvider.GetRequiredService<IDirectTokenCounter>(),
            serviceProvider.GetService<ILogger<DirectContextCompressor>>()));
        services.AddSingleton<IConversationTitleGenerator>(serviceProvider => new ConversationTitleGenerator(
            serviceProvider.GetRequiredService<IAiChatClientFactory>(),
            serviceProvider.GetService<ILogger<ConversationTitleGenerator>>()));
        RegisterPolicySource(
            services,
            options.CompressionPolicySourceFactory,
            options.RegisterDefaultPolicySources,
            DisabledDirectCompressionPolicySource.Instance);
        services.AddSingleton(serviceProvider =>
            new DirectPromptMeter(serviceProvider.GetRequiredService<IDirectTokenCounter>()));
        services.AddSingleton(serviceProvider => new DirectCompactionStep(
            serviceProvider.GetRequiredService<DirectPromptMeter>(),
            serviceProvider.GetRequiredService<DirectContextCompressor>()));
        services.AddSingleton(serviceProvider =>
            new DirectTurnRunFactory(
                serviceProvider.GetRequiredService<DirectPromptMeter>(),
                serviceProvider.GetRequiredService<DirectCompactionStep>(),
                serviceProvider.GetRequiredService<IAttachmentContentReader>()));
        services.AddSingleton(serviceProvider =>
            new DirectTurnPreparer(
                serviceProvider.GetRequiredService<IAiChatClientFactory>(),
                serviceProvider.GetRequiredService<IDirectTurnCapabilityResolver>(),
                serviceProvider.GetRequiredService<IDirectCompressionPolicySource>(),
                serviceProvider.GetRequiredService<DirectCompactionStep>(),
                serviceProvider.GetRequiredService<IAttachmentContentReader>(),
                serviceProvider.GetService<ILogger<DirectTurnPreparer>>()));
        services.AddSingleton<IDirectTokenCounter>(serviceProvider =>
            new DirectTokenCounter(serviceProvider.GetService<ILogger<DirectTokenCounter>>()));
        services.AddSingleton<CapabilityContentCache>();
        services.AddSingleton<SkillCapabilitySource>();
        services.AddSingleton<PluginCapabilitySource>();
        services.AddSingleton<McpCapabilitySource>();
        if (options.SubagentTaskCoordinatorFactory is { } coordinatorFactory)
        {
            services.AddSingleton(coordinatorFactory);
        }

        if (options.SubagentDefinitionCatalogFactory is { } catalogFactory)
        {
            services.AddSingleton(catalogFactory);
        }

        services.AddSingleton(serviceProvider => options.RequireSubagentCoordination
            ? new SubagentCapabilitySource(
                serviceProvider.GetRequiredService<ISubagentTaskCoordinator>(),
                serviceProvider.GetRequiredService<ISubagentDefinitionCatalog>())
            : new SubagentCapabilitySource(
                serviceProvider.GetService<ISubagentTaskCoordinator>(),
                serviceProvider.GetService<ISubagentDefinitionCatalog>()));
        services.AddSingleton<IDirectTurnCapabilityResolver, DirectTurnCapabilityResolver>();
        RegisterPolicySource(
            services,
            options.NetworkProxySourceFactory,
            options.RegisterDefaultPolicySources,
            DefaultNetworkProxySource.Instance);
        services.AddSingleton<AiProviderHttpClientProvider>();
        services.AddSingleton<OpenAiModelListClient>();
        services.AddSingleton<AnthropicModelListClient>();
        services.AddSingleton<IAiProviderAdapter>(serviceProvider =>
            new OpenAiProviderAdapter(
                AiProviderKind.OpenAI,
                serviceProvider.GetService<ILogger<OpenAiProviderAdapter>>(),
                serviceProvider.GetRequiredService<OpenAiModelListClient>(),
                serviceProvider.GetRequiredService<AiProviderHttpClientProvider>()));
        services.AddSingleton<IAiProviderAdapter>(serviceProvider =>
            new OpenAiProviderAdapter(
                AiProviderKind.OpenAICompatible,
                serviceProvider.GetService<ILogger<OpenAiProviderAdapter>>(),
                serviceProvider.GetRequiredService<OpenAiModelListClient>(),
                serviceProvider.GetRequiredService<AiProviderHttpClientProvider>()));
        services.AddSingleton<IAiProviderAdapter>(serviceProvider =>
            new AnthropicProviderAdapter(
                serviceProvider.GetService<ILogger<AnthropicProviderAdapter>>(),
                serviceProvider.GetRequiredService<AnthropicModelListClient>(),
                serviceProvider.GetRequiredService<AiProviderHttpClientProvider>()));
        services.AddSingleton<AiProviderRegistry>();
        services.AddSingleton<AiProviderSettingsService>();
        services.AddSingleton<IAiProviderSettingsService>(provider => provider.GetRequiredService<AiProviderSettingsService>());
        services.AddSingleton<IAiModelCatalog>(provider => provider.GetRequiredService<AiProviderSettingsService>());
        services.AddSingleton<IAiChatClientFactory, AiChatClientFactory>();
        services.AddSingleton<GeneratedImageFileStore>();
        services.AddSingleton<IGeneratedImageStore>(serviceProvider =>
            serviceProvider.GetRequiredService<GeneratedImageFileStore>());
        services.AddSingleton<IImageGenerationService>(serviceProvider =>
            new ImageGenerationService(
                serviceProvider.GetRequiredService<IAiProviderRepository>(),
                serviceProvider.GetRequiredService<AiProviderRegistry>(),
                serviceProvider.GetRequiredService<ISecretProtector>(),
                serviceProvider.GetRequiredService<AiProviderHttpClientProvider>()));
        services.AddSingleton<WorkspaceFileService>();
        services.AddSingleton<WorkspaceSearchService>();
        RegisterPolicySource(
            services,
            options.WorkspaceShellPreferenceSourceFactory,
            options.RegisterDefaultPolicySources,
            DefaultWorkspaceShellPreferenceSource.Instance);
        services.AddSingleton(serviceProvider => new WorkspaceShellRunner(
            serviceProvider.GetRequiredService<IWorkspaceShellPreferenceSource>(),
            serviceProvider.GetRequiredService<INetworkProxySource>(),
            serviceProvider.GetRequiredService<ISystemProxyReader>(),
            serviceProvider.GetRequiredService<IProcessJobFactory>(),
            serviceProvider.GetRequiredService<IShellExecutableLocator>()));
        services.AddSingleton<IWorkspaceToolService, WorkspaceToolService>();
        services.AddSingleton<WorkspaceAgentToolset>();
        services.AddSingleton<TodoToolset>();
        services.AddSingleton<AskUserToolset>();
        services.AddSingleton<DirectAgentChatRuntime>();
        services.AddSingleton<IAgentRuntimeAdapter>(serviceProvider =>
            serviceProvider.GetRequiredService<DirectAgentChatRuntime>());
        services.AddSingleton<IAgentChatRuntime>(serviceProvider =>
            new DispatchingAgentChatRuntime(
                serviceProvider.GetServices<IAgentRuntimeAdapter>(),
                serviceProvider.GetService<ILogger<DispatchingAgentChatRuntime>>()));
        return services;
    }

    public static void ValidateSelfClawInfrastructureComposition(this IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        var expectation = services.GetService<InfrastructureCompositionExpectation>()
            ?? throw new InvalidOperationException(
                "SelfClaw Infrastructure composition has not been registered via AddSelfClawInfrastructure.");

        if (expectation.RejectDefaultPolicySources)
        {
            ValidateNonFallbackPolicySource<IDirectCompressionPolicySource, DisabledDirectCompressionPolicySource>(services);
            ValidateNonFallbackPolicySource<INetworkProxySource, DefaultNetworkProxySource>(services);
            ValidateNonFallbackPolicySource<IWorkspaceShellPreferenceSource, DefaultWorkspaceShellPreferenceSource>(services);
        }

        if (expectation.RequireSubagentCoordination)
        {
            if (services.GetService<ISubagentTaskCoordinator>() is null)
            {
                throw new InvalidOperationException(
                    "Startup composition check failed: ISubagentTaskCoordinator is required but was not registered.");
            }

            if (services.GetService<ISubagentDefinitionCatalog>() is null)
            {
                throw new InvalidOperationException(
                    "Startup composition check failed: ISubagentDefinitionCatalog is required but was not registered.");
            }

            _ = services.GetRequiredService<SubagentCapabilitySource>();
        }
    }

    public static async Task InitializeSelfClawInfrastructureAsync(
        this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.ValidateSelfClawInfrastructureComposition();
        await services.GetRequiredService<IConversationRepository>().InitializeAsync(cancellationToken).ConfigureAwait(false);
        await services.GetRequiredService<SqliteStartupRecovery>().RecoverAsync(cancellationToken).ConfigureAwait(false);
        await services.GetRequiredService<IAiProviderRepository>().InitializeAsync(cancellationToken).ConfigureAwait(false);
        await services.GetRequiredService<IExtensionPackageRepository>().InitializeAsync(cancellationToken).ConfigureAwait(false);
        await services.GetRequiredService<ExtensionCatalog>().ReconcileAsync(cancellationToken).ConfigureAwait(false);
        await services.GetRequiredService<UserSkillDiscoveryService>().DiscoverAndRegisterAsync(cancellationToken).ConfigureAwait(false);
    }

    private static void RegisterPolicySource<TService>(
        IServiceCollection services,
        Func<IServiceProvider, TService>? explicitFactory,
        bool registerDefaultFallback,
        TService fallbackInstance)
        where TService : class
    {
        if (explicitFactory is not null)
        {
            services.AddSingleton(explicitFactory);
            return;
        }

        if (registerDefaultFallback)
        {
            services.TryAddSingleton(fallbackInstance);
        }
    }

    private static void ValidateNonFallbackPolicySource<TService, TFallback>(IServiceProvider services)
        where TService : class
        where TFallback : class, TService
    {
        var registered = services.GetServices<TService>().ToArray();
        if (registered.Length == 0)
        {
            throw new InvalidOperationException(
                $"Startup composition check failed: {typeof(TService).Name} is not registered.");
        }

        if (registered.Any(instance => instance is TFallback))
        {
            throw new InvalidOperationException(
                $"Startup composition check failed: {typeof(TService).Name} includes fallback implementation {typeof(TFallback).Name}.");
        }

        if (services.GetRequiredService<TService>() is TFallback)
        {
            throw new InvalidOperationException(
                $"Startup composition check failed: {typeof(TService).Name} resolved to fallback implementation {typeof(TFallback).Name}.");
        }
    }
}
