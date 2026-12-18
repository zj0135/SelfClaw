using CommunityToolkit.Mvvm.ComponentModel;
using SelfClaw.Application.Workspace;
using SelfClaw.Core.Interfaces;
using SelfClaw.Core.Models;
using SelfClaw.Presentation.Shell;

namespace SelfClaw.Presentation.Workspace;

public sealed partial class WorkspaceSelectorViewModel : ObservableObject, IWorkspaceSelectionController
{
    private readonly ConversationWorkspaceService _workspaces;
    private readonly ShellSelectionState _selectionState;
    private readonly IFileDialogService? _fileDialogs;
    private readonly IUiDispatcher? _dispatcher;
    private readonly List<WorkspaceRoot> _workspaceRoots = [];
    private WorkspaceRoot? _selectedWorkspaceRoot;
    private int _workspaceLoadVersion;

    internal WorkspaceSelectorViewModel(
        ConversationWorkspaceService workspaces,
        ShellSelectionState selectionState,
        IFileDialogService? fileDialogs = null,
        IUiDispatcher? dispatcher = null)
    {
        ArgumentNullException.ThrowIfNull(workspaces);
        ArgumentNullException.ThrowIfNull(selectionState);
        _workspaces = workspaces;
        _selectionState = selectionState;
        _fileDialogs = fileDialogs;
        _dispatcher = dispatcher;
    }

    public WorkspaceSelectorViewModel(
        ConversationWorkspaceService workspaces,
        IFileDialogService? fileDialogs = null,
        IUiDispatcher? dispatcher = null)
        : this(workspaces, new ShellSelectionState(), fileDialogs, dispatcher)
    {
    }

    public event Action? WorkspaceSelectionChanged;

    public event Action? WorkspaceRootDeleted;

    public event Action? StateInvalidated;

    public string? SelectedWorkspaceRootPath => _selectedWorkspaceRoot?.RootPath;

    public WorkspaceRoot? SelectedWorkspaceRoot => _selectedWorkspaceRoot;

    public IReadOnlyList<WorkspaceRoot> WorkspaceRoots => _workspaceRoots.ToArray();

    public Task ReloadWorkspaceRootsAsync() => ReloadWorkspaceRootsCoreAsync(probeGitState: true);

    public Task ReloadWorkspaceRootListAsync() => ReloadWorkspaceRootsCoreAsync(probeGitState: false);

    public async Task ReloadWorkspaceSelectionAsync()
    {
        var version = _selectionState.SelectionVersion;
        await ReloadWorkspaceRootsAsync();
        if (version == _selectionState.SelectionVersion)
        {
            WorkspaceSelectionChanged?.Invoke();
        }
        else
        {
            StateInvalidated?.Invoke();
        }
    }

    public void SelectWorkspaceRoot(Guid? workspaceRootId)
    {
        var workspaceRoot = workspaceRootId is Guid id
            ? _workspaceRoots.FirstOrDefault(root => root.Id == id)
            : null;

        if (workspaceRootId is not null && workspaceRoot is null)
        {
            throw new InvalidOperationException("The selected workspace root no longer exists.");
        }

        SelectWorkspaceRootCore(workspaceRoot, notifyInvalidation: false);
        WorkspaceSelectionChanged?.Invoke();
    }

    public async Task<WorkspaceRoot> SelectOrAddWorkspaceRootAsync(string rootPath)
    {
        ArgumentNullException.ThrowIfNull(rootPath);
        var version = _selectionState.SelectionVersion;
        var root = await _workspaces.AddAsync(rootPath);
        // 添加一个目录只写一行 workspace_roots；重载列表不需要为此重新探测所有已登记的根
        // （每根 8 个 git.exe）。新根自身的 git 状态由工作区桥在回包时按需探测一次。
        await ReloadWorkspaceRootListAsync();
        if (version == _selectionState.SelectionVersion)
        {
            SelectWorkspaceRootCore(_workspaceRoots.FirstOrDefault(item => item.Id == root.Id) ?? root, notifyInvalidation: false);
            WorkspaceSelectionChanged?.Invoke();
        }

        return root;
    }

    public async Task<WorkspaceRoot?> BrowseWorkspaceFolderAsync(
        nint ownerHandle,
        CancellationToken cancellationToken = default)
    {
        if (_fileDialogs is null)
        {
            throw new InvalidOperationException("File dialog service is not configured.");
        }

        var selectedPath = await _fileDialogs.PickWorkspaceFolderAsync(
            ownerHandle,
            ResolveInitialPickerDirectory(),
            cancellationToken);
        if (string.IsNullOrWhiteSpace(selectedPath))
        {
            return null;
        }

        return await SelectOrAddWorkspaceRootAsync(selectedPath);
    }

    public async Task DeleteWorkspaceRootAsync(Guid workspaceRootId)
    {
        if (workspaceRootId == Guid.Empty)
        {
            return;
        }

        await _workspaces.DeleteRootAsync(workspaceRootId);
        // 删掉一个根不会改变其他根的 git 状态，重新探测它们只是把同一批 git 进程再跑一遍：
        // 每个仓库根要起 8 个 git.exe，五个根就是四秒。列表数据本来就随根一起从库里读出来了，
        // 需要新 git 状态的地方（选中根的详情、显式刷新）自己会去探测。
        await ReloadWorkspaceRootListAsync();
        WorkspaceRootDeleted?.Invoke();
    }

    internal void ClearSelectedWorkspaceRoot()
        => SelectWorkspaceRootCore(null, notifyInvalidation: false);

    internal void SyncSelectedWorkspaceRoot(Guid? workspaceRootId)
        => SelectWorkspaceRootCore(
            workspaceRootId is Guid id ? _workspaceRoots.FirstOrDefault(root => root.Id == id) : null,
            notifyInvalidation: false);

    internal void EnsureWorkspaceRootPresent(WorkspaceRoot root)
    {
        if (_workspaceRoots.All(item => item.Id != root.Id))
        {
            _workspaceRoots.Add(root);
            OnPropertyChanged(nameof(WorkspaceRoots));
        }
    }

    private async Task ReloadWorkspaceRootsCoreAsync(bool probeGitState)
    {
        var version = ++_workspaceLoadVersion;
        var roots = probeGitState
            ? await _workspaces.ListAsync()
            : await _workspaces.ListRootsAsync();
        _dispatcher?.VerifyAccess();
        if (version != _workspaceLoadVersion)
        {
            return;
        }

        var selectedId = _selectedWorkspaceRoot?.Id;
        _workspaceRoots.Clear();
        _workspaceRoots.AddRange(roots);
        OnPropertyChanged(nameof(WorkspaceRoots));
        SelectWorkspaceRootCore(
            selectedId is Guid id ? roots.FirstOrDefault(root => root.Id == id) : null,
            notifyInvalidation: false);
    }

    private void SelectWorkspaceRootCore(WorkspaceRoot? workspaceRoot, bool notifyInvalidation)
    {
        _dispatcher?.VerifyAccess();
        if (_selectedWorkspaceRoot?.Id == workspaceRoot?.Id)
        {
            if (!ReferenceEquals(_selectedWorkspaceRoot, workspaceRoot))
            {
                _selectedWorkspaceRoot = workspaceRoot;
                OnPropertyChanged(nameof(SelectedWorkspaceRoot));
                OnPropertyChanged(nameof(SelectedWorkspaceRootPath));
            }

            return;
        }

        _selectionState.AdvanceSelectionVersion();
        _selectedWorkspaceRoot = workspaceRoot;
        OnPropertyChanged(nameof(SelectedWorkspaceRoot));
        OnPropertyChanged(nameof(SelectedWorkspaceRootPath));
        if (notifyInvalidation)
        {
            StateInvalidated?.Invoke();
        }
    }

    private string ResolveInitialPickerDirectory()
    {
        var selectedPath = _selectedWorkspaceRoot?.RootPath;
        if (!string.IsNullOrWhiteSpace(selectedPath) && Directory.Exists(selectedPath))
        {
            return selectedPath;
        }

        var desktopPath = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        if (!string.IsNullOrWhiteSpace(desktopPath) && Directory.Exists(desktopPath))
        {
            return desktopPath;
        }

        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return string.IsNullOrWhiteSpace(userProfile) ? AppContext.BaseDirectory : userProfile;
    }
}
