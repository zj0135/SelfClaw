using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using SelfClaw.Application.Agents;
using SelfClaw.Application.Agents.Definitions;
using SelfClaw.Application.Attachments;
using SelfClaw.Application.ConversationInputs;
using SelfClaw.Application.Runtime;
using SelfClaw.Application.Workspace;
using SelfClaw.Core.Interfaces;
using SelfClaw.Core.Models;
using SelfClaw.Core.Runtime;
using SelfClaw.Core.Storage;
using SelfClaw.Presentation.Shell;
using SelfClaw.Presentation.Workspace;

namespace SelfClaw.Presentation.Transcript;

public sealed partial class ComposerViewModel : ObservableObject, IDisposable
{
    private readonly AgentSettingsService _agentSettings;
    private readonly ConversationRunCoordinator _runs;
    private readonly IConversationInputCoordinator _conversationInputs;
    private readonly ConversationWorkspaceService _workspaces;
    private readonly IConversationRepository _conversationRepository;
    private readonly WorkspaceSelectorViewModel _workspaceSelector;
    private readonly ShellSelectionState _selectionState;
    private readonly ILogger<ComposerViewModel> _logger;
    private readonly IUiDispatcher? _dispatcher;
    private readonly AttachmentAppService? _attachments;
    private readonly IMediaAssetUriResolver? _assetUriResolver;
    private readonly List<DesktopAgentDefinition> _agents = [];
    private readonly List<MessageAttachmentRecord> _pendingAttachments = [];
    private string _selectedAgentId = DesktopAgentDefinitionService.BuildAgentId;
    private ToolPermissionMode _selectedToolPermissionMode = ToolPermissionMode.RequireApproval;
    private bool _disposed;

    internal ComposerViewModel(
        AgentSettingsService agentSettings,
        ConversationRunCoordinator runs,
        IConversationInputCoordinator conversationInputs,
        ConversationWorkspaceService workspaces,
        IConversationRepository conversationRepository,
        WorkspaceSelectorViewModel workspaceSelector,
        ShellSelectionState selectionState,
        ILogger<ComposerViewModel> logger,
        IUiDispatcher? dispatcher = null,
        AttachmentAppService? attachments = null,
        IMediaAssetUriResolver? assetUriResolver = null)
    {
        ArgumentNullException.ThrowIfNull(agentSettings);
        ArgumentNullException.ThrowIfNull(runs);
        ArgumentNullException.ThrowIfNull(conversationInputs);
        ArgumentNullException.ThrowIfNull(workspaces);
        ArgumentNullException.ThrowIfNull(conversationRepository);
        ArgumentNullException.ThrowIfNull(workspaceSelector);
        ArgumentNullException.ThrowIfNull(selectionState);
        ArgumentNullException.ThrowIfNull(logger);

        _agentSettings = agentSettings;
        _runs = runs;
        _conversationInputs = conversationInputs;
        _workspaces = workspaces;
        _conversationRepository = conversationRepository;
        _workspaceSelector = workspaceSelector;
        _selectionState = selectionState;
        _logger = logger;
        _dispatcher = dispatcher;
        _attachments = attachments;
        _assetUriResolver = assetUriResolver;
        _agentSettings.Changed += OnAgentsChanged;
    }

    public ComposerViewModel(
        AgentSettingsService agentSettings,
        ConversationRunCoordinator runs,
        IConversationInputCoordinator conversationInputs,
        ConversationWorkspaceService workspaces,
        IConversationRepository conversationRepository,
        WorkspaceSelectorViewModel workspaceSelector,
        ILogger<ComposerViewModel> logger,
        IUiDispatcher? dispatcher = null,
        AttachmentAppService? attachments = null,
        IMediaAssetUriResolver? assetUriResolver = null)
        : this(
            agentSettings,
            runs,
            conversationInputs,
            workspaces,
            conversationRepository,
            workspaceSelector,
            new ShellSelectionState(),
            logger,
            dispatcher,
            attachments,
            assetUriResolver)
    {
    }

    public event Action? AgentSelectionChanged;

    public event Action? StateInvalidated;

    internal event Action<ConversationRecord, bool>? ConversationAdmitted;

    public string SelectedAgentId => _selectedAgentId;

    public DesktopAgentDefinition SelectedAgent => ResolveSelectedAgent();

    public IReadOnlyList<DesktopAgentDefinition> Agents => _agents.ToArray();

    public ToolPermissionMode SelectedToolPermissionMode => _selectedToolPermissionMode;

    public string SelectedToolPermissionModeWire => ToToolPermissionModeWire(_selectedToolPermissionMode);

    public IReadOnlyList<MessageAttachmentRecord> PendingAttachments => _pendingAttachments.ToArray();

    public void ReloadAgents()
    {
        var selectedId = _selectionState.SelectedConversation?.AgentId ?? _selectedAgentId;
        _agents.Clear();
        _agents.AddRange(_agentSettings.ListAgents());
        SelectAgentCore(selectedId);
        OnPropertyChanged(nameof(Agents));
        OnPropertyChanged(nameof(SelectedAgentId));
        OnPropertyChanged(nameof(SelectedAgent));
    }

    public Task SelectAgentAsync(string? agentId)
    {
        var normalizedAgentId = NormalizeAgentId(agentId);
        var nextAgent = ResolveAgent(normalizedAgentId);
        if (string.Equals(_selectedAgentId, nextAgent.Id, StringComparison.OrdinalIgnoreCase))
        {
            return Task.CompletedTask;
        }

        SelectAgentCore(nextAgent.Id);
        _selectionState.AdvanceSelectionVersion();
        AgentSelectionChanged?.Invoke();
        StateInvalidated?.Invoke();
        return Task.CompletedTask;
    }

    public Task SelectToolPermissionModeAsync(string? mode)
    {
        var parsed = ParseToolPermissionMode(mode);
        if (parsed is null || parsed == _selectedToolPermissionMode)
        {
            return Task.CompletedTask;
        }

        SetToolPermissionMode(parsed.Value);
        StateInvalidated?.Invoke();
        return Task.CompletedTask;
    }

    public Task<PromptSubmissionResult> SubmitPromptAsync(
        string prompt,
        string? workspaceMode = null,
        Guid? modelProfileId = null,
        Guid? conversationId = null,
        string? clientRequestId = null,
        bool newConversation = false,
        IReadOnlyList<MessageAttachmentRecord>? attachments = null)
    {
        ArgumentNullException.ThrowIfNull(prompt);

        var normalizedPrompt = prompt.Trim();
        if (normalizedPrompt.Length == 0)
        {
            return Task.FromResult(new PromptSubmissionResult(false));
        }

        var usedPendingAttachments = attachments is null && _pendingAttachments.Count > 0;
        var resolvedAttachments = attachments ?? (usedPendingAttachments ? _pendingAttachments.ToArray() : null);

        var selectedConversation = _selectionState.SelectedConversation;
        if (conversationId is { } target && selectedConversation?.Id != target)
        {
            return SubmitToTargetAsync(
                target,
                clientRequestId,
                normalizedPrompt,
                workspaceMode,
                modelProfileId,
                newConversation,
                resolvedAttachments,
                usedPendingAttachments);
        }

        return SendAndClearPendingAsync(
            new PromptSubmissionSnapshot(
                normalizedPrompt,
                selectedConversation,
                _workspaceSelector.SelectedWorkspaceRoot,
                _selectedToolPermissionMode,
                modelProfileId,
                _selectedAgentId,
                ParseWorkspaceMode(workspaceMode),
                _selectionState.SelectionVersion,
                conversationId,
                clientRequestId,
                resolvedAttachments),
            usedPendingAttachments);
    }

    public async Task<IReadOnlyList<MessageAttachmentRecord>> PickAttachmentsAsync(
        Guid conversationId,
        nint ownerHandle,
        bool allowMultiple = true,
        CancellationToken cancellationToken = default)
    {
        if (_attachments is null)
        {
            throw new InvalidOperationException("Attachment service is not configured.");
        }

        var records = await _attachments.PickAndIngestAsync(conversationId, ownerHandle, allowMultiple, cancellationToken);
        if (records.Count > 0)
        {
            _pendingAttachments.AddRange(records);
            OnPropertyChanged(nameof(PendingAttachments));
        }

        return records;
    }

    public async Task<MessageAttachmentRecord> IngestBase64AttachmentAsync(
        Guid conversationId,
        string fileName,
        string mediaType,
        string? dataBase64,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        ArgumentNullException.ThrowIfNull(mediaType);
        if (_attachments is null)
        {
            throw new InvalidOperationException("Attachment service is not configured.");
        }

        var record = await _attachments.IngestBase64Async(conversationId, fileName, mediaType, dataBase64, cancellationToken);
        _pendingAttachments.Add(record);
        OnPropertyChanged(nameof(PendingAttachments));
        return record;
    }

    public async Task DiscardAttachmentAsync(
        Guid conversationId,
        Guid attachmentId,
        CancellationToken cancellationToken = default)
    {
        if (_attachments is null)
        {
            throw new InvalidOperationException("Attachment service is not configured.");
        }

        await _attachments.DiscardAsync(conversationId, attachmentId, cancellationToken);
        if (_pendingAttachments.RemoveAll(item => item.Id == attachmentId) > 0)
        {
            OnPropertyChanged(nameof(PendingAttachments));
        }
    }

    public void ClearPendingAttachments()
    {
        if (_pendingAttachments.Count == 0)
        {
            return;
        }

        _pendingAttachments.Clear();
        OnPropertyChanged(nameof(PendingAttachments));
    }

    public Uri? ResolveAttachmentPreviewUri(MessageAttachmentRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (_attachments is null || _assetUriResolver is null)
        {
            return null;
        }

        return AttachmentPathRules.TryResolveExistingRelativePath(
                _attachments.AttachmentsRoot,
                record.StoragePath,
                out var relativePath)
            ? _assetUriResolver.ResolveAttachmentUri(relativePath)
            : null;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _agentSettings.Changed -= OnAgentsChanged;
    }

    internal void SyncFromConversation(ConversationRecord conversation)
    {
        SetToolPermissionMode(conversation.ToolPermissionMode);
        SelectAgentCore(conversation.AgentId);
    }

    internal void SyncSelectedAgentFromConversation(ConversationRecord conversation)
        => SelectAgentCore(conversation.AgentId);

    internal DesktopAgentDefinition ResolveSelectedAgent()
        => ResolveAgent(_selectedAgentId);

    private async Task<PromptSubmissionResult> SubmitToTargetAsync(
        Guid target,
        string? requestId,
        string prompt,
        string? workspaceMode,
        Guid? modelId,
        bool isNew,
        IReadOnlyList<MessageAttachmentRecord>? attachments,
        bool clearPendingOnAccept)
    {
        var selectedRoot = _workspaceSelector.SelectedWorkspaceRoot;
        var selectedPermission = _selectedToolPermissionMode;
        var selectedAgent = _selectedAgentId;
        var selectionVersion = _selectionState.SelectionVersion;
        var conversation = await _conversationRepository.GetConversationAsync(target);
        if (conversation is null && !isNew)
        {
            return new PromptSubmissionResult(false, "该会话已删除或不可用。");
        }

        var root = conversation is null
            ? selectedRoot
            : (await _workspaces.ListRootsAsync()).FirstOrDefault(item => item.Id == conversation.WorkspaceRootId);
        return await SendAndClearPendingAsync(
            new PromptSubmissionSnapshot(
                prompt,
                conversation,
                root,
                conversation?.ToolPermissionMode ?? selectedPermission,
                modelId,
                conversation?.AgentId ?? selectedAgent,
                ParseWorkspaceMode(workspaceMode),
                selectionVersion,
                target,
                requestId,
                attachments),
            clearPendingOnAccept);
    }

    private async Task<PromptSubmissionResult> SendAndClearPendingAsync(
        PromptSubmissionSnapshot submission,
        bool clearPendingOnAccept)
    {
        var result = await SendAsync(submission);
        if (result.Accepted && clearPendingOnAccept)
        {
            ClearPendingAttachments();
        }

        return result;
    }

    private async Task<PromptSubmissionResult> SendAsync(PromptSubmissionSnapshot submission)
    {
        if (submission.ConversationId is null && submission.SelectionVersion != _selectionState.SelectionVersion)
        {
            return new PromptSubmissionResult(false, "当前选择已改变，请重试。");
        }

        AgentRuntimeDefinition agent;
        try
        {
            agent = ResolveRuntimeAgent(submission.Conversation?.AgentId ?? submission.AgentId);
        }
        catch (Exception exception)
        {
            return new PromptSubmissionResult(false, exception.Message);
        }

        if (agent.Mode != AgentExecutionMode.Direct)
        {
            return new PromptSubmissionResult(false, $"Execution mode '{agent.Mode}' is not supported.");
        }

        var conversationId = submission.Conversation?.Id ?? submission.ConversationId ?? Guid.NewGuid();
        return await SubmitDirectAsync(submission, agent, conversationId);
    }

    /// <summary>
    /// Every Direct send is accepted into the durable queue and advanced only by the dispatcher.
    /// There is no idle bypass: the same accept → dispatcher → single admission path serves a new
    /// conversation, an idle follow-up and a queued follow-up.
    /// </summary>
    private async Task<PromptSubmissionResult> SubmitDirectAsync(
        PromptSubmissionSnapshot submission,
        AgentRuntimeDefinition agent,
        Guid conversationId)
    {
        using var operation = _runs.TryBeginInputOperation(conversationId);
        if (operation is null)
        {
            return new PromptSubmissionResult(false, "当前会话正在删除或应用正在退出。");
        }

        PreparedConversationWorkspace? prepared = null;
        var persisted = false;
        try
        {
            prepared = await _workspaces.PrepareAsync(
                conversationId,
                submission.Conversation,
                submission.WorkspaceRoot,
                submission.WorkspaceMode,
                submission.Prompt,
                operation.CancellationToken);
            var conversation = submission.Conversation ?? CreateConversationRecord(conversationId, submission, agent, prepared.WorkspaceRoot);
            var result = await _conversationInputs.SubmitAsync(
                new ConversationInputSubmission(
                    conversationId,
                    submission.ClientRequestId ?? Guid.NewGuid().ToString("N"),
                    submission.Prompt,
                    agent,
                    submission.ModelProfileId,
                    prepared.WorkspaceRoot,
                    submission.ToolPermissionMode,
                    conversation,
                    submission.Attachments),
                operation.CancellationToken);
            if (!result.Accepted)
            {
                return new PromptSubmissionResult(false, ConversationInputReasonText.Describe(result.Reason));
            }

            persisted = true;
            if (prepared.Provisioned && prepared.WorkspaceRoot is { } root)
            {
                _workspaceSelector.EnsureWorkspaceRootPresent(root);
            }

            ConversationAdmitted?.Invoke(conversation, submission.SelectionVersion == _selectionState.SelectionVersion);
            return new PromptSubmissionResult(true, ConversationId: conversationId);
        }
        catch (OperationCanceledException) when (operation.CancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Failed to accept a Direct input.");
            return new PromptSubmissionResult(false, exception.Message);
        }
        finally
        {
            if (!persisted && prepared?.Provisioned == true)
            {
                try
                {
                    await _workspaces.DiscardAsync(prepared);
                }
                catch (Exception exception)
                {
                    _logger.LogError(exception, "Failed to discard a rejected workspace root.");
                }
            }
        }
    }

    private static ConversationRecord CreateConversationRecord(
        Guid conversationId,
        PromptSubmissionSnapshot submission,
        AgentRuntimeDefinition agent,
        WorkspaceRoot? workspaceRoot)
    {
        var now = DateTimeOffset.UtcNow;
        return new ConversationRecord(
            conversationId,
            ConversationTitles.FromPrompt(submission.Prompt),
            workspaceRoot?.Id,
            ConversationMode.Programming,
            submission.ToolPermissionMode,
            agent.Id,
            now,
            now);
    }

    private DesktopAgentDefinition ResolveAgent(string? agentId)
    {
        var normalizedAgentId = NormalizeAgentId(agentId);
        return _agents.FirstOrDefault(item => string.Equals(item.Id, normalizedAgentId, StringComparison.OrdinalIgnoreCase))
               ?? new DesktopAgentDefinition(
                   normalizedAgentId,
                   $"{normalizedAgentId} (不可用)",
                   "代理定义已删除或不可用。",
                   AgentExecutionMode.Direct,
                   AgentRuntimeDefinition.NoneToolPolicy,
                   [],
                   [],
                   [],
                   [],
                   string.Empty,
                   string.Empty,
                   false,
                   ["代理定义不可用。"]);
    }

    private void SelectAgentCore(string? agentId)
    {
        var nextAgent = ResolveAgent(string.IsNullOrWhiteSpace(agentId) ? DesktopAgentDefinitionService.BuildAgentId : agentId);
        if (string.Equals(_selectedAgentId, nextAgent.Id, StringComparison.Ordinal))
        {
            return;
        }

        _selectedAgentId = nextAgent.Id;
        OnPropertyChanged(nameof(SelectedAgentId));
        OnPropertyChanged(nameof(SelectedAgent));
    }

    private void SetToolPermissionMode(ToolPermissionMode mode)
    {
        if (_selectedToolPermissionMode == mode)
        {
            return;
        }

        _selectedToolPermissionMode = mode;
        OnPropertyChanged(nameof(SelectedToolPermissionMode));
        OnPropertyChanged(nameof(SelectedToolPermissionModeWire));
    }

    private AgentRuntimeDefinition ResolveRuntimeAgent(string? agentId)
    {
        var agent = ResolveAgent(agentId);
        if (!_agents.Any(item => string.Equals(item.Id, agent.Id, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException($"代理 '{agent.Id}' 已不可用，请恢复定义或选择其他代理新建会话。");
        }

        return new AgentRuntimeDefinition(
            agent.Id,
            agent.Name,
            agent.Description,
            agent.Mode,
            agent.ToolPolicy,
            agent.PluginIds.ToArray(),
            agent.SkillIds.ToArray(),
            agent.McpServerIds.ToArray(),
            agent.SubagentIds.ToArray(),
            agent.Instructions);
    }

    private void OnAgentsChanged()
    {
        if (_disposed || _dispatcher?.IsShuttingDown == true)
        {
            return;
        }

        if (_dispatcher is not null && !_dispatcher.CheckAccess())
        {
            _dispatcher.Post(() =>
            {
                if (!_disposed)
                {
                    ReloadAgents();
                    StateInvalidated?.Invoke();
                }
            });
            return;
        }

        ReloadAgents();
        StateInvalidated?.Invoke();
    }

    private static string NormalizeAgentId(string? agentId)
        => agentId?.Trim().ToLowerInvariant() ?? string.Empty;

    private static ToolPermissionMode? ParseToolPermissionMode(string? mode)
        => mode?.Trim().ToLowerInvariant() switch
        {
            "require-approval" => ToolPermissionMode.RequireApproval,
            "full-access" => ToolPermissionMode.FullAccess,
            _ => null
        };

    private static string ToToolPermissionModeWire(ToolPermissionMode mode)
        => mode switch
        {
            ToolPermissionMode.FullAccess => "full-access",
            _ => "require-approval"
        };

    private static GitWorkspaceMode ParseWorkspaceMode(string? mode)
        => mode?.Trim().ToLowerInvariant() switch
        {
            "worktree" or "managed-worktree" => GitWorkspaceMode.ManagedWorktree,
            _ => GitWorkspaceMode.Local
        };
}
