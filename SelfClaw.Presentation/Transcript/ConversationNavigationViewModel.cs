using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using SelfClaw.Application.AgentActivity;
using SelfClaw.Application.Runtime;
using SelfClaw.Core.Interfaces;
using SelfClaw.Core.Models;
using SelfClaw.Presentation.Activities;
using SelfClaw.Presentation.Shell;
using SelfClaw.Presentation.Workspace;

namespace SelfClaw.Presentation.Transcript;

public sealed partial class ConversationNavigationViewModel : ObservableObject, IActivityPanelScopeSource, IDisposable
{
    private const int MaximumConversationTitleLength = 120;

    private readonly IConversationRepository _conversationRepository;
    private readonly ConversationSessionCoordinator _conversationSessions;
    private readonly AgentActivityCoordinator _agentActivityCoordinator;
    private readonly ConversationDeletionService _deletion;
    private readonly ConversationTitleService _titleService;
    private readonly WorkspaceSelectorViewModel _workspaces;
    private readonly ComposerViewModel _composer;
    private readonly ShellSelectionState _selectionState;
    private readonly ILogger<ConversationNavigationViewModel> _logger;
    private readonly IUiDispatcher? _dispatcher;
    private readonly List<ConversationRecord> _allConversations = [];
    private readonly List<ConversationRecord> _filteredConversations = [];
    private ConversationRecord? _selectedConversation;
    private Task _selectionLoadTask = Task.CompletedTask;
    private int _conversationLoadVersion;
    private bool _disposed;

    internal ConversationNavigationViewModel(
        IConversationRepository conversationRepository,
        ConversationSessionCoordinator conversationSessions,
        AgentActivityCoordinator agentActivityCoordinator,
        ConversationDeletionService deletion,
        ConversationTitleService titleService,
        WorkspaceSelectorViewModel workspaces,
        ComposerViewModel composer,
        ShellSelectionState selectionState,
        ILogger<ConversationNavigationViewModel> logger,
        IUiDispatcher? dispatcher = null)
    {
        ArgumentNullException.ThrowIfNull(conversationRepository);
        ArgumentNullException.ThrowIfNull(conversationSessions);
        ArgumentNullException.ThrowIfNull(agentActivityCoordinator);
        ArgumentNullException.ThrowIfNull(deletion);
        ArgumentNullException.ThrowIfNull(titleService);
        ArgumentNullException.ThrowIfNull(workspaces);
        ArgumentNullException.ThrowIfNull(composer);
        ArgumentNullException.ThrowIfNull(selectionState);
        ArgumentNullException.ThrowIfNull(logger);

        _conversationRepository = conversationRepository;
        _conversationSessions = conversationSessions;
        _agentActivityCoordinator = agentActivityCoordinator;
        _deletion = deletion;
        _titleService = titleService;
        _workspaces = workspaces;
        _composer = composer;
        _selectionState = selectionState;
        _logger = logger;
        _dispatcher = dispatcher;

        _titleService.TitleChanged += OnConversationTitleChanged;
        _workspaces.WorkspaceSelectionChanged += OnWorkspaceSelectionChanged;
        _workspaces.WorkspaceRootDeleted += OnWorkspaceRootDeleted;
        _composer.AgentSelectionChanged += OnAgentSelectionChanged;
        _composer.ConversationAdmitted += OnConversationAdmitted;
    }

    public ConversationNavigationViewModel(
        IConversationRepository conversationRepository,
        ConversationSessionCoordinator conversationSessions,
        AgentActivityCoordinator agentActivityCoordinator,
        ConversationDeletionService deletion,
        ConversationTitleService titleService,
        WorkspaceSelectorViewModel workspaces,
        ComposerViewModel composer,
        ILogger<ConversationNavigationViewModel> logger,
        IUiDispatcher? dispatcher = null)
        : this(
            conversationRepository,
            conversationSessions,
            agentActivityCoordinator,
            deletion,
            titleService,
            workspaces,
            composer,
            new ShellSelectionState(),
            logger,
            dispatcher)
    {
    }

    public event Action? StateInvalidated;

    public ConversationRecord? SelectedConversation => _selectedConversation;

    public IReadOnlyList<ConversationRecord> FilteredConversations => _filteredConversations.ToArray();

    public IReadOnlyList<ConversationRecord> AllConversations => _allConversations.ToArray();

    public Task StartNewConversationAsync(bool keepWorkspace = false)
        => SelectConversationCoreAsync(
            null,
            clearWorkspace: !keepWorkspace || _workspaces.SelectedWorkspaceRoot?.IsManagedWorktree == true);

    public Task SelectConversationAsync(Guid conversationId, CancellationToken cancellationToken = default)
    {
        var conversation = _filteredConversations.FirstOrDefault(item => item.Id == conversationId)
            ?? _allConversations.FirstOrDefault(item => item.Id == conversationId);
        if (conversation is null || conversation.Kind != ConversationKind.Interactive)
        {
            throw new InvalidOperationException("The selected conversation no longer exists.");
        }

        return SelectConversationCoreAsync(conversation, cancellationToken: cancellationToken);
    }

    public Task DeleteConversationAsync(Guid conversationId, bool removeManagedWorktree = false)
        => DeleteConversationsAsync([conversationId], removeManagedWorktree);

    public async Task DeleteConversationsAsync(IEnumerable<Guid> conversationIds, bool removeManagedWorktree = false)
    {
        ArgumentNullException.ThrowIfNull(conversationIds);
        var requestedIds = conversationIds.Where(id => id != Guid.Empty).ToHashSet();
        var deleteIds = _allConversations.Where(item => requestedIds.Contains(item.Id)).Select(item => item.Id).ToArray();
        if (deleteIds.Length == 0)
        {
            return;
        }

        try
        {
            await _deletion.DeleteAsync(deleteIds, removeManagedWorktree);
        }
        finally
        {
            // Deleting a conversation only releases a checkout; re-probing every workspace root
            // with git is expensive and unnecessary unless a worktree was actually removed.
            if (removeManagedWorktree)
            {
                await _workspaces.ReloadWorkspaceRootsAsync();
            }
            else
            {
                await _workspaces.ReloadWorkspaceRootListAsync();
            }

            await ReloadConversationsAsync();
        }
    }

    public async Task RenameConversationAsync(Guid conversationId, string title)
    {
        ArgumentNullException.ThrowIfNull(title);
        _dispatcher?.VerifyAccess();
        var normalized = title.Trim();
        if (conversationId == Guid.Empty || normalized.Length == 0)
        {
            return;
        }

        if (normalized.Length > MaximumConversationTitleLength)
        {
            normalized = normalized[..MaximumConversationTitleLength];
        }

        var existing = _allConversations.FirstOrDefault(item => item.Id == conversationId);
        if (existing is null || string.Equals(existing.Title, normalized, StringComparison.Ordinal))
        {
            return;
        }

        // 只改标题，不碰 updated_at_utc：重命名不是会话活动，不该改写侧栏排序。
        await _conversationRepository.UpsertConversationAsync(existing with { Title = normalized });
        await ReloadConversationsAsync();
    }

    public async Task ReloadConversationsAsync()
    {
        var version = ++_conversationLoadVersion;
        var conversations = await _conversationRepository.ListConversationsAsync();
        _dispatcher?.VerifyAccess();
        if (version != _conversationLoadVersion)
        {
            return;
        }

        var selectedId = _selectedConversation?.Id;
        _allConversations.Clear();
        _allConversations.AddRange(conversations.Where(conversation =>
            conversation.Kind == ConversationKind.Interactive));
        OnPropertyChanged(nameof(AllConversations));
        ApplyConversationFilter(selectedId);
    }

    public Task WaitForSelectionLoadAsync() => _selectionLoadTask;

    public IReadOnlyList<ConversationRecord> GetNavigationConversations()
        => _allConversations.Where(MatchesNavigationConversation).ToArray();

    public Guid? CaptureActivityParent()
        => _selectedConversation is { Kind: ConversationKind.Interactive } parent ? parent.Id : null;

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _titleService.TitleChanged -= OnConversationTitleChanged;
        _workspaces.WorkspaceSelectionChanged -= OnWorkspaceSelectionChanged;
        _workspaces.WorkspaceRootDeleted -= OnWorkspaceRootDeleted;
        _composer.AgentSelectionChanged -= OnAgentSelectionChanged;
        _composer.ConversationAdmitted -= OnConversationAdmitted;
    }

    private Task SelectConversationCoreAsync(
        ConversationRecord? conversation,
        bool clearWorkspace = false,
        CancellationToken cancellationToken = default)
    {
        _dispatcher?.VerifyAccess();
        if (conversation is null && clearWorkspace)
        {
            _workspaces.ClearSelectedWorkspaceRoot();
        }

        if (_selectedConversation?.Id == conversation?.Id)
        {
            SetSelectedConversation(conversation);
            return _selectionLoadTask;
        }

        SetSelectedConversation(conversation);
        _agentActivityCoordinator.SetSelectedConversation(conversation?.Id);
        var version = _selectionState.AdvanceSelectionVersion();
        _selectionLoadTask = LoadSelectedConversationAsync(conversation, version, cancellationToken);
        StateInvalidated?.Invoke();
        return _selectionLoadTask;
    }

    private async Task LoadSelectedConversationAsync(
        ConversationRecord? conversation,
        int version,
        CancellationToken cancellationToken)
    {
        try
        {
            await _conversationSessions.SelectAsync(conversation?.Id, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Failed to load conversation {ConversationId}.", conversation?.Id);
            throw;
        }

        if (version != _selectionState.SelectionVersion || _selectedConversation?.Id != conversation?.Id)
        {
            return;
        }

        if (conversation is not null)
        {
            _workspaces.SyncSelectedWorkspaceRoot(conversation.WorkspaceRootId);
            _composer.SyncFromConversation(conversation);
        }

        ReplaceFilteredConversations(GetFilteredConversations());
        StateInvalidated?.Invoke();
    }

    private void ApplyConversationFilter(Guid? preferredConversationId = null)
    {
        var filtered = GetFilteredConversations().ToArray();
        ReplaceFilteredConversations(filtered);

        var targetConversation = filtered.FirstOrDefault(item => item.Id == preferredConversationId)
            ?? filtered.FirstOrDefault(item => item.Id == _selectedConversation?.Id);

        if (_selectedConversation?.Id == targetConversation?.Id)
        {
            // 同一个会话被重新读出来（标题自动总结、重命名）：选中记录必须跟着列表走，
            // 否则下一次发送会拿旧快照把已经变过的标题写回去。
            SetSelectedConversation(targetConversation);
            StateInvalidated?.Invoke();
            return;
        }

        _ = SelectConversationCoreAsync(targetConversation);
    }

    private void OnConversationAdmitted(ConversationRecord conversation, bool preferSelection)
    {
        _dispatcher?.VerifyAccess();
        // composer 的会话快照可能早于库里的标题变化（自动总结、重命名），标题只能来自列表：
        // 拿快照回填会让侧栏退回首条消息的截断标题。
        var storedTitle = _allConversations.FirstOrDefault(item => item.Id == conversation.Id)?.Title ?? conversation.Title;
        // 老会话再发一条时带的是入库时的旧 updated_at，而侧栏排序与「归档」判定都读它：
        // 不在这里刷新，刚发过消息的会话会继续赖在归档里到下次重载列表为止。
        var admitted = conversation with { Title = storedTitle, UpdatedAtUtc = DateTimeOffset.UtcNow };
        _allConversations.RemoveAll(item => item.Id == admitted.Id);
        _allConversations.Insert(0, admitted);
        OnPropertyChanged(nameof(AllConversations));
        if (preferSelection)
        {
            _workspaces.SyncSelectedWorkspaceRoot(admitted.WorkspaceRootId);
            _composer.SyncSelectedAgentFromConversation(admitted);
            _ = SelectConversationCoreAsync(admitted);
        }

        ReplaceFilteredConversations(GetFilteredConversations());
        StateInvalidated?.Invoke();
    }

    private void OnWorkspaceSelectionChanged()
    {
        if (_composer.Agents.Count == 0)
        {
            return;
        }

        ApplyConversationFilter();
    }

    private void OnWorkspaceRootDeleted() => _ = ReloadConversationsAsync();

    private void OnAgentSelectionChanged() => ApplyConversationFilter(_selectedConversation?.Id);

    private void OnConversationTitleChanged(Guid conversationId)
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
                    _ = ReloadConversationsAsync();
                }
            });
            return;
        }

        _ = ReloadConversationsAsync();
    }

    private void SetSelectedConversation(ConversationRecord? conversation)
    {
        _selectionState.SelectedConversation = conversation;
        SetProperty(ref _selectedConversation, conversation, nameof(SelectedConversation));
    }

    private IEnumerable<ConversationRecord> GetFilteredConversations()
        => _allConversations.Where(MatchesConversationFilter);

    private bool MatchesConversationFilter(ConversationRecord conversation)
    {
        if (conversation.Kind != ConversationKind.Interactive ||
            conversation.Mode != ConversationMode.Programming)
        {
            return false;
        }

        if (!string.Equals(conversation.AgentId, _composer.ResolveSelectedAgent().Id, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return _workspaces.SelectedWorkspaceRoot is null
            ? conversation.WorkspaceRootId is null
            : conversation.WorkspaceRootId == _workspaces.SelectedWorkspaceRoot.Id;
    }

    private bool MatchesNavigationConversation(ConversationRecord conversation)
        => conversation.Kind == ConversationKind.Interactive &&
           conversation.Mode == ConversationMode.Programming &&
           string.Equals(conversation.AgentId, _composer.ResolveSelectedAgent().Id, StringComparison.OrdinalIgnoreCase);

    private void ReplaceFilteredConversations(IEnumerable<ConversationRecord> source)
    {
        _filteredConversations.Clear();
        _filteredConversations.AddRange(source);
        OnPropertyChanged(nameof(FilteredConversations));
    }
}
