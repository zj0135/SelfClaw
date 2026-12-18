using SelfClaw.Core.Interfaces;
using SelfClaw.Core.Models;

namespace SelfClaw.Application.Workspace;

/// <summary>
/// 应用层工作区浏览与状态探测服务：承载工作目录树枚举、已登记根路径解析、
/// 常见目录与默认选择器目录定位，以及短窗口内的 Git 状态探测去重缓存。
/// </summary>
public sealed class WorkspaceWorkbenchService
{
    private const long GitStateReuseWindowMs = 1000;
    private const int TreeEntryLimit = 250;

    private readonly IWorkspaceToolService _workspaceToolService;
    private readonly IGitWorkspaceQuery? _gitWorkspaceQuery;
    private readonly object _gitStateGate = new();
    private readonly Dictionary<Guid, GitStateProbe> _gitStateProbes = [];

    public WorkspaceWorkbenchService(
        IWorkspaceToolService workspaceToolService,
        IGitWorkspaceQuery? gitWorkspaceQuery = null)
    {
        ArgumentNullException.ThrowIfNull(workspaceToolService);
        _workspaceToolService = workspaceToolService;
        _gitWorkspaceQuery = gitWorkspaceQuery;
    }

    public Task<GitWorkspaceState?> ResolveGitStateAsync(
        WorkspaceRoot? root,
        CancellationToken cancellationToken = default)
    {
        if (root is null || _gitWorkspaceQuery is not { } gitWorkspaceQuery)
        {
            return Task.FromResult<GitWorkspaceState?>(null);
        }

        return ResolveGitStateCoreAsync(root, gitWorkspaceQuery, cancellationToken);
    }

    public async Task<WorkspaceTreeListing> ListTreeAsync(
        IReadOnlyList<WorkspaceRoot> roots,
        Guid workspaceRootId,
        string? relativePath,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(roots);
        var root = FindWorkspaceRoot(roots, workspaceRootId);
        var entries = await _workspaceToolService
            .ListFilesAsync(root.RootPath, relativePath, cancellationToken)
            .ConfigureAwait(false);

        return new WorkspaceTreeListing(
            root.Id,
            root.Name,
            root.RootPath,
            relativePath ?? string.Empty,
            entries,
            entries.Count >= TreeEntryLimit,
            TreeEntryLimit);
    }

    public string ResolveExistingRootPath(IReadOnlyList<WorkspaceRoot> roots, Guid workspaceRootId)
    {
        ArgumentNullException.ThrowIfNull(roots);
        var root = FindWorkspaceRoot(roots, workspaceRootId);
        if (!Directory.Exists(root.RootPath))
        {
            throw new DirectoryNotFoundException($"工作目录已不存在：{root.RootPath}");
        }

        return root.RootPath;
    }

    public string ResolveInitialPickerDirectory(WorkspaceRoot? selected)
    {
        var selectedPath = selected?.RootPath;
        if (!string.IsNullOrWhiteSpace(selectedPath) && Directory.Exists(selectedPath))
        {
            return selectedPath;
        }

        return ResolveDefaultDirectory();
    }

    public string ResolveDefaultDirectory()
    {
        var desktopPath = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        if (!string.IsNullOrWhiteSpace(desktopPath) && Directory.Exists(desktopPath))
        {
            return desktopPath;
        }

        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return string.IsNullOrWhiteSpace(userProfile) ? AppContext.BaseDirectory : userProfile;
    }

    public IReadOnlyList<WorkspaceCommonFolder> GetCommonFolders()
    {
        var desktopPath = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        return string.IsNullOrWhiteSpace(desktopPath) || !Directory.Exists(desktopPath)
            ? []
            : [new WorkspaceCommonFolder("desktop", "Desktop", desktopPath)];
    }

    public string ResolveDirectoryDisplayName(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var normalizedPath = Path.TrimEndingDirectorySeparator(path);
        var name = Path.GetFileName(normalizedPath);
        return string.IsNullOrWhiteSpace(name) ? normalizedPath : name;
    }

    private async Task<GitWorkspaceState?> ResolveGitStateCoreAsync(
        WorkspaceRoot root,
        IGitWorkspaceQuery gitWorkspaceQuery,
        CancellationToken cancellationToken)
    {
        Task<GitWorkspaceState> probe;
        lock (_gitStateGate)
        {
            PruneGitStateProbes();
            var existing = _gitStateProbes.GetValueOrDefault(root.Id);
            if (existing?.InFlight is { } inFlight)
            {
                probe = inFlight;
            }
            else if (existing?.State is { } reusable &&
                     Environment.TickCount64 - existing.ProbedAt < GitStateReuseWindowMs)
            {
                return reusable;
            }
            else
            {
                probe = StartGitStateProbe(root, gitWorkspaceQuery);
            }
        }

        return cancellationToken.CanBeCanceled
            ? await probe.WaitAsync(cancellationToken).ConfigureAwait(false)
            : await probe.ConfigureAwait(false);
    }

    private Task<GitWorkspaceState> StartGitStateProbe(WorkspaceRoot root, IGitWorkspaceQuery gitWorkspaceQuery)
    {
        var completion = new TaskCompletionSource<GitWorkspaceState>(TaskCreationOptions.RunContinuationsAsynchronously);
        // Register before starting: a synchronous completion would otherwise overwrite itself with in-flight state.
        _gitStateProbes[root.Id] = new GitStateProbe(completion.Task, null, Environment.TickCount64);
        _ = RunGitStateProbeAsync(root, gitWorkspaceQuery, completion);
        return completion.Task;
    }

    private async Task RunGitStateProbeAsync(
        WorkspaceRoot root,
        IGitWorkspaceQuery gitWorkspaceQuery,
        TaskCompletionSource<GitWorkspaceState> completion)
    {
        try
        {
            var state = await gitWorkspaceQuery.GetStateAsync(root, CancellationToken.None).ConfigureAwait(false);
            lock (_gitStateGate)
            {
                _gitStateProbes[root.Id] = new GitStateProbe(null, state, Environment.TickCount64);
            }

            completion.TrySetResult(state);
        }
        catch (Exception exception)
        {
            lock (_gitStateGate)
            {
                _gitStateProbes.Remove(root.Id);
            }

            completion.TrySetException(exception);
        }
    }

    private void PruneGitStateProbes()
    {
        if (_gitStateProbes.Count == 0)
        {
            return;
        }

        var now = Environment.TickCount64;
        var expired = _gitStateProbes
            .Where(entry => entry.Value.InFlight is null && now - entry.Value.ProbedAt >= GitStateReuseWindowMs)
            .Select(entry => entry.Key)
            .ToArray();
        foreach (var workspaceRootId in expired)
        {
            _gitStateProbes.Remove(workspaceRootId);
        }
    }

    private static WorkspaceRoot FindWorkspaceRoot(IReadOnlyList<WorkspaceRoot> roots, Guid workspaceRootId)
    {
        if (workspaceRootId == Guid.Empty)
        {
            throw new ArgumentException("workspaceRootId is required.");
        }

        return roots.FirstOrDefault(candidate => candidate.Id == workspaceRootId)
            ?? throw new InvalidOperationException("该工作目录已不在工作区列表中。");
    }
}
