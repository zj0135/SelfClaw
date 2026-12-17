using System.Text.Json;
using SelfClaw.Application.Agents.Definitions;
using SelfClaw.Core.Interfaces;
using SelfClaw.Core.Models;

namespace SelfClaw.Application.Extensions;

/// <summary>
/// Application workbench service for extension management: merges Agent assignment bindings into
/// extension views, computes effective skills per Agent, coordinates package import summaries, and
/// tracks state revisions independently of any UI shell.
/// </summary>
public sealed class ExtensionWorkbenchService
{
    private readonly IExtensionSettingsService _settingsService;
    private readonly IExtensionPackageRepository _packageRepository;
    private readonly DesktopAgentDefinitionService _agentDefinitionService;
    private readonly IExtensionStateChangeNotifier _stateChangeNotifier;
    private readonly IFileDialogService _fileDialogs;

    public ExtensionWorkbenchService(
        IExtensionSettingsService settingsService,
        IExtensionPackageRepository packageRepository,
        DesktopAgentDefinitionService agentDefinitionService,
        IExtensionStateChangeNotifier stateChangeNotifier,
        IFileDialogService fileDialogs)
    {
        ArgumentNullException.ThrowIfNull(settingsService);
        ArgumentNullException.ThrowIfNull(packageRepository);
        ArgumentNullException.ThrowIfNull(agentDefinitionService);
        ArgumentNullException.ThrowIfNull(stateChangeNotifier);
        ArgumentNullException.ThrowIfNull(fileDialogs);

        _settingsService = settingsService;
        _packageRepository = packageRepository;
        _agentDefinitionService = agentDefinitionService;
        _stateChangeNotifier = stateChangeNotifier;
        _fileDialogs = fileDialogs;
    }

    public event Action<long>? StateChanged
    {
        add => _stateChangeNotifier.StateChanged += value;
        remove => _stateChangeNotifier.StateChanged -= value;
    }

    public async Task<ExtensionPackageImportResult?> PickAndImportPackageAsync(
        nint ownerHandle,
        ExtensionKind kind,
        CancellationToken cancellationToken = default)
    {
        var selectedPath = await _fileDialogs
            .PickExtensionPackageFileAsync(ownerHandle, kind, cancellationToken)
            .ConfigureAwait(false);
        if (selectedPath is null)
        {
            return null;
        }

        return await ImportPackageAsync(kind, selectedPath, cancellationToken).ConfigureAwait(false);
    }

    public async Task<ExtensionPackageImportResult> ImportPackageAsync(
        ExtensionKind kind,
        string selectedPath,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(selectedPath);

        var package = await _settingsService.ImportPackageAsync(kind, selectedPath, cancellationToken).ConfigureAwait(false);
        var record = await _packageRepository.GetPackageAsync(kind, package.Id, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("Imported package was not persisted.");
        using var manifestDocument = JsonDocument.Parse(record.ManifestJson);
        var revision = await AdvanceMutationRevisionAsync(cancellationToken).ConfigureAwait(false);
        var summary = new ExtensionPackageImportSummary(
            manifestDocument.RootElement.Clone(),
            record.ContentHash,
            CountPackageFiles(record.InstallPath));
        return new ExtensionPackageImportResult(package, revision, summary);
    }

    public async Task<ExtensionSettingsState> GetStateAsync(
        string? activeAgentId = null,
        CancellationToken cancellationToken = default)
    {
        var state = await _settingsService.GetStateAsync(cancellationToken).ConfigureAwait(false);
        var agents = _agentDefinitionService.LoadAll().Select(CreateAgentView).ToArray();
        var revision = _stateChangeNotifier.AdvanceTo(state.Revision);
        return state with
        {
            Revision = revision,
            ActiveAgentId = ResolveActiveAgentId(agents, activeAgentId),
            Agents = agents,
            Plugins = AddAssignments(state.Plugins, agents, agent => agent.PluginIds),
            Skills = AddManagedAssignments(state.Skills, agents, agent => agent.SkillIds),
            McpServers = AddMcpAssignments(state.McpServers, agents)
        };
    }

    public async Task<EffectiveSkillsResult> ListEffectiveSkillsAsync(
        string? requestedAgentId,
        string? activeAgentId = null,
        CancellationToken cancellationToken = default)
    {
        var agents = _agentDefinitionService.LoadAll().Select(CreateAgentView).ToArray();
        var agentId = requestedAgentId ?? ResolveActiveAgentId(agents, activeAgentId)
            ?? throw new InvalidOperationException("No active Agent is available.");
        var agent = agents.FirstOrDefault(candidate => IdEquals(candidate.Id, agentId))
            ?? throw new KeyNotFoundException($"Agent '{agentId}' was not found.");
        var state = await _settingsService.GetStateAsync(cancellationToken).ConfigureAwait(false);
        var skills = state.Skills
            .Where(skill => skill.Enabled &&
                            skill.Status == ExtensionStatus.Ready &&
                            (string.IsNullOrWhiteSpace(skill.SourcePluginId)
                                ? agent.SkillIds.Contains(skill.Id, StringComparer.OrdinalIgnoreCase)
                                : agent.PluginIds.Contains(skill.SourcePluginId, StringComparer.OrdinalIgnoreCase)))
            .OrderBy(skill => skill.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return new EffectiveSkillsResult(agent, skills, _stateChangeNotifier.AdvanceTo(state.Revision));
    }

    public async Task<long> SetEnabledAsync(
        ExtensionItemKey key,
        bool enabled,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(key);
        await _settingsService.SetEnabledAsync(key, enabled, cancellationToken).ConfigureAwait(false);
        return await AdvanceMutationRevisionAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<long> DeleteAsync(
        ExtensionItemKey key,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(key);
        await _settingsService.DeleteAsync(key, cancellationToken).ConfigureAwait(false);
        return await AdvanceMutationRevisionAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<McpServerSaveResult> SaveMcpServerAsync(
        SaveMcpServerCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        var server = await _settingsService.SaveMcpServerAsync(command, cancellationToken).ConfigureAwait(false);
        var revision = await AdvanceMutationRevisionAsync(cancellationToken).ConfigureAwait(false);
        return new McpServerSaveResult(server, revision);
    }

    public async Task<McpServerTestResult> TestMcpServerAsync(
        string id,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        var result = await _settingsService.TestMcpServerAsync(id, cancellationToken).ConfigureAwait(false);
        var revision = await AdvanceMutationRevisionAsync(cancellationToken).ConfigureAwait(false);
        return new McpServerTestResult(result, revision);
    }

    private async Task<long> AdvanceMutationRevisionAsync(CancellationToken cancellationToken)
    {
        var state = await _settingsService.GetStateAsync(cancellationToken).ConfigureAwait(false);
        return _stateChangeNotifier.AdvanceTo(state.Revision);
    }

    private static string? ResolveActiveAgentId(
        IReadOnlyList<ExtensionAgentView> agents,
        string? activeAgentId)
        => agents.Any(agent => string.Equals(agent.Id, activeAgentId, StringComparison.OrdinalIgnoreCase))
            ? activeAgentId
            : agents.FirstOrDefault(agent => string.Equals(
                agent.Id,
                DesktopAgentDefinitionService.BuildAgentId,
                StringComparison.OrdinalIgnoreCase))?.Id;

    private static IReadOnlyList<ExtensionPackageView> AddAssignments(
        IReadOnlyList<ExtensionPackageView> packages,
        IReadOnlyList<ExtensionAgentView> agents,
        Func<ExtensionAgentView, IReadOnlyList<string>> selectIds)
        => packages.Select(package => package with
        {
            AssignedAgentIds = agents
                .Where(agent => selectIds(agent).Contains(package.Id, StringComparer.OrdinalIgnoreCase))
                .Select(agent => agent.Id)
                .ToArray()
        }).ToArray();

    private static IReadOnlyList<ExtensionPackageView> AddManagedAssignments(
        IReadOnlyList<ExtensionPackageView> packages,
        IReadOnlyList<ExtensionAgentView> agents,
        Func<ExtensionAgentView, IReadOnlyList<string>> selectIds)
        => packages.Select(package => package with
        {
            AssignedAgentIds = agents
                .Where(agent => string.IsNullOrWhiteSpace(package.SourcePluginId)
                    ? selectIds(agent).Contains(package.Id, StringComparer.OrdinalIgnoreCase)
                    : agent.PluginIds.Contains(package.SourcePluginId, StringComparer.OrdinalIgnoreCase))
                .Select(agent => agent.Id)
                .ToArray()
        }).ToArray();

    private static IReadOnlyList<McpServerView> AddMcpAssignments(
        IReadOnlyList<McpServerView> servers,
        IReadOnlyList<ExtensionAgentView> agents)
        => servers.Select(server => server with
        {
            AssignedAgentIds = agents
                .Where(agent => string.IsNullOrWhiteSpace(server.SourcePluginId)
                    ? agent.McpServerIds.Contains(server.Id, StringComparer.OrdinalIgnoreCase)
                    : agent.PluginIds.Contains(server.SourcePluginId, StringComparer.OrdinalIgnoreCase))
                .Select(agent => agent.Id)
                .ToArray()
        }).ToArray();

    private static ExtensionAgentView CreateAgentView(DesktopAgentDefinition agent)
        => new(agent.Id, agent.Name, agent.PluginIds, agent.SkillIds, agent.McpServerIds);

    private static bool IdEquals(string left, string right)
        => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    private static int CountPackageFiles(string installPath)
        => Directory.Exists(installPath)
            ? Directory.EnumerateFiles(installPath, "*", SearchOption.AllDirectories).Count()
            : 0;
}
