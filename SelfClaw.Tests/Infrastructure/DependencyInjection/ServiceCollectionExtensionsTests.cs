using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using SelfClaw.Core.Interfaces;
using SelfClaw.Core.Models;
using SelfClaw.Core.Options;
using SelfClaw.Core.Runtime;
using SelfClaw.Core.Runtime.Agent;
using SelfClaw.Infrastructure;
using SelfClaw.Infrastructure.Agents.Runtime;
using SelfClaw.Infrastructure.Agents.Subagents.Persistence;
using SelfClaw.Infrastructure.AiProviders;
using SelfClaw.Infrastructure.AiProviders.Abstractions;
using SelfClaw.Infrastructure.Automation;
using SelfClaw.Infrastructure.Data.Sqlite.Repositories;
using SelfClaw.Infrastructure.ImageGeneration;
using SelfClaw.Infrastructure.Network;
using SelfClaw.Infrastructure.Processes;
using SelfClaw.Tests.TestDoubles;

namespace SelfClaw.Tests.Infrastructure.DependencyInjection;

public sealed class ServiceCollectionExtensionsTests : IDisposable
{
    private readonly string _rootPath;

    public ServiceCollectionExtensionsTests()
    {
        _rootPath = Path.Combine(Path.GetTempPath(), "SelfClawTests", Guid.NewGuid().ToString("N"));
    }

    [Fact]
    public async Task Dispatcher_routes_direct_mode_to_the_in_process_runtime()
    {
        var storagePaths = StoragePathDefaults.Create(
            _rootPath,
            Path.Combine(_rootPath, "selfclaw.db"),
            Path.Combine(_rootPath, "secrets"));
        var services = new ServiceCollection();
        services.AddSingleton<ISecretProtector, InMemorySecretProtector>();
        services.AddSelfClawInfrastructure(storagePaths);

        await using var provider = services.BuildServiceProvider();
        await provider.GetRequiredService<IAiProviderRepository>().InitializeAsync();
        var runtime = provider.GetRequiredService<IAgentChatRuntime>();
        var request = new DirectChatTurnRequest(
            Guid.NewGuid(),
            Guid.NewGuid(),
            WorkspaceRoot: null,
            new AgentRuntimeDefinition(
                "direct", "Direct", "test", AgentExecutionMode.Direct,
                AgentRuntimeDefinition.SystemToolPolicy, [], [], [], [], ""),
            Messages: [],
            Turns: [],
            ModelProfileId: null,
            ToolPermissionMode.RequireApproval,
            ToolApprovalHandler: null,
            new DirectTurnExecutionContext(DirectTurnOrigin.Interactive, null, null));

        var events = new List<AgentStreamEvent>();
        await foreach (var streamEvent in runtime.StreamTurnAsync(request))
        {
            events.Add(streamEvent);
        }

        events.Should().ContainSingle().Which.Should().BeOfType<RunCompletedEvent>()
            .Which.ErrorMessage.Should().Contain("Direct").And.Contain("default");
    }

    [Fact]
    public async Task AddSelfClawInfrastructure_registers_repository_and_runtime_services()
    {
        var storagePaths = StoragePathDefaults.Create(
            _rootPath,
            Path.Combine(_rootPath, "selfclaw.db"),
            Path.Combine(_rootPath, "secrets"));
        var services = new ServiceCollection();
        services.AddSingleton<ISecretProtector, InMemorySecretProtector>();

        services.AddSelfClawInfrastructure(storagePaths);

        await using var provider = services.BuildServiceProvider();
        var repository = provider.GetRequiredService<IAiProviderRepository>();
        var packageRepository = provider.GetRequiredService<IExtensionPackageRepository>();
        var mcpServerRepository = provider.GetRequiredService<IMcpServerRepository>();
        var extensionSettingsService = provider.GetRequiredService<IExtensionSettingsService>();
        var subagentTaskRepository = provider.GetRequiredService<ISubagentTaskStore>();
        var subagentTaskExecutionStore = provider.GetRequiredService<ISubagentTaskExecutionStore>();
        var workspaceRoots = provider.GetRequiredService<IWorkspaceRootRepository>();
        var gitWorkspaces = provider.GetRequiredService<IGitWorkspaceStore>();
        var preflight = provider.GetRequiredService<ISubagentTaskPreflight>();
        var runtime = provider.GetRequiredService<IAgentChatRuntime>();
        var adapters = provider.GetServices<IAiProviderAdapter>().ToArray();
        var registry = provider.GetRequiredService<AiProviderRegistry>();
        var settingsService = provider.GetRequiredService<IAiProviderSettingsService>();
        var modelCatalog = provider.GetRequiredService<IAiModelCatalog>();
        var chatClientFactory = provider.GetRequiredService<IAiChatClientFactory>();
        var scheduleCalculator = provider.GetRequiredService<IAutomationScheduleCalculator>();
        var generatedImageStore = provider.GetRequiredService<IGeneratedImageStore>();
        var systemProxyReader = provider.GetRequiredService<ISystemProxyReader>();
        var processJobFactory = provider.GetRequiredService<IProcessJobFactory>();
        var shellLocator = provider.GetRequiredService<IShellExecutableLocator>();

        repository.Should().BeOfType<SqliteAiProviderRepository>();
        packageRepository.Should().BeOfType<SqliteExtensionRepository>();
        mcpServerRepository.Should().BeSameAs(packageRepository);
        extensionSettingsService.Should().NotBeNull();
        modelCatalog.Should().BeSameAs(settingsService);
        subagentTaskRepository.Should().BeOfType<SqliteSubagentTaskRepository>();
        subagentTaskExecutionStore.Should().BeSameAs(subagentTaskRepository);
        workspaceRoots.Should().BeOfType<SqliteWorkspaceRepository>();
        gitWorkspaces.Should().BeSameAs(workspaceRoots);
        preflight.Should().NotBeNull();
        runtime.Should().BeOfType<DispatchingAgentChatRuntime>();
        adapters.Select(adapter => adapter.ProviderKind).Should().BeEquivalentTo(new[]
        {
            AiProviderKind.OpenAI,
            AiProviderKind.OpenAICompatible,
            AiProviderKind.Anthropic
        });
        registry.GetRequiredAdapter(AiProviderKind.OpenAI).ProviderKind.Should().Be(AiProviderKind.OpenAI);
        registry.GetRequiredAdapter(AiProviderKind.OpenAICompatible).ProviderKind.Should()
            .Be(AiProviderKind.OpenAICompatible);
        registry.GetRequiredAdapter(AiProviderKind.Anthropic).ProviderKind.Should().Be(AiProviderKind.Anthropic);
        settingsService.Should().BeOfType<AiProviderSettingsService>();
        chatClientFactory.Should().BeOfType<AiChatClientFactory>();
        scheduleCalculator.Should().BeOfType<AutomationScheduleCalculator>();
        generatedImageStore.Should().BeOfType<GeneratedImageFileStore>();
        systemProxyReader.Should().BeOfType<NullSystemProxyReader>();
        systemProxyReader.TryReadAddress().Should().BeNull();
        processJobFactory.Should().BeOfType<NullProcessJobFactory>();
        processJobFactory.TryCreate().Should().BeNull();
        shellLocator.Should().BeOfType<NullShellExecutableLocator>();
        shellLocator.TryFindExecutable(WorkspaceShellKind.GitBash).Should().BeNull();
    }

    public void Dispose()
    {
        if (!Directory.Exists(_rootPath))
        {
            return;
        }

        try
        {
            Directory.Delete(_rootPath, true);
        }
        catch (IOException)
        {
        }
    }
}
