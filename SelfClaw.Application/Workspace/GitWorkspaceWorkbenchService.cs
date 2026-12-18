using SelfClaw.Core.Interfaces;
using SelfClaw.Core.Models;

namespace SelfClaw.Application.Workspace;

/// <summary>
/// 应用层 Git 工作树操作编排：承载目标工作区根匹配、工作树释放所有权校验与移除后状态回读规则。
/// </summary>
public sealed class GitWorkspaceWorkbenchService
{
    private readonly IGitWorkspaceQuery _workspaceQuery;
    private readonly IGitWorkspaceManager _workspaceManager;
    private readonly IGitMergeManager _mergeManager;
    private readonly IGitWorkspaceStore _workspaceStore;

    public GitWorkspaceWorkbenchService(
        IGitWorkspaceQuery workspaceQuery,
        IGitWorkspaceManager workspaceManager,
        IGitMergeManager mergeManager,
        IGitWorkspaceStore workspaceStore)
    {
        ArgumentNullException.ThrowIfNull(workspaceQuery);
        ArgumentNullException.ThrowIfNull(workspaceManager);
        ArgumentNullException.ThrowIfNull(mergeManager);
        ArgumentNullException.ThrowIfNull(workspaceStore);

        _workspaceQuery = workspaceQuery;
        _workspaceManager = workspaceManager;
        _mergeManager = mergeManager;
        _workspaceStore = workspaceStore;
    }

    public WorkspaceRoot ResolveTargetRoot(
        IReadOnlyList<WorkspaceRoot> roots,
        WorkspaceRoot? selected,
        string? workspaceRootPath)
    {
        ArgumentNullException.ThrowIfNull(roots);
        if (string.IsNullOrWhiteSpace(workspaceRootPath))
        {
            return selected ?? throw new InvalidOperationException("请先选择一个工作目录。");
        }

        var normalized = NormalizePath(workspaceRootPath);
        return roots.FirstOrDefault(root =>
                string.Equals(NormalizePath(root.RootPath), normalized, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"找不到工作树“{workspaceRootPath}”，请刷新后重试。");
    }

    public Task<GitWorkspaceState> GetStateAsync(WorkspaceRoot root, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(root);
        return _workspaceQuery.GetStateAsync(root, cancellationToken);
    }

    public Task<GitWorkspaceState> CreateBranchAsync(
        WorkspaceRoot root,
        string branchName,
        string? startPoint,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(branchName);
        return _workspaceManager.CreateBranchAsync(root, branchName, startPoint, cancellationToken);
    }

    public Task<GitWorkspaceState> SwitchBranchAsync(
        WorkspaceRoot root,
        string branchName,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(branchName);
        return _workspaceManager.SwitchBranchAsync(root, branchName, cancellationToken);
    }

    public Task<GitWorkspaceState> DeleteBranchAsync(
        WorkspaceRoot root,
        string branchName,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(branchName);
        return _workspaceManager.DeleteBranchAsync(root, branchName, cancellationToken);
    }

    public Task<GitMergeResult> MergeAsync(WorkspaceRoot root, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(root);
        return _mergeManager.MergeAsync(root, cancellationToken);
    }

    public Task<GitWorkspaceState> AbortMergeAsync(WorkspaceRoot root, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(root);
        return _mergeManager.AbortAsync(root, cancellationToken);
    }

    public Task RemoveManagedWorktreeAsync(
        WorkspaceRoot root,
        bool force,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(root);
        return force
            ? _workspaceManager.ForceRemoveManagedWorktreeAsync(root, cancellationToken)
            : _workspaceManager.RemoveManagedWorktreeAsync(root, cancellationToken);
    }

    public async Task<GitWorkspaceState> ReleaseWorktreeAsync(
        WorkspaceRoot root,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(root);
        var checkout = await _workspaceStore.GetCheckoutAsync(root.Id, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("当前工作目录不是 SelfClaw 工作树。");
        if (checkout.OwnerConversationId is not Guid ownerConversationId)
        {
            throw new InvalidOperationException("当前工作树没有绑定会话。");
        }

        await _workspaceStore.ReleaseConversationAsync(ownerConversationId, cancellationToken).ConfigureAwait(false);
        return await _workspaceQuery.GetStateAsync(root, cancellationToken).ConfigureAwait(false);
    }

    public async Task<GitWorkspaceState> ReadStateAfterWorktreeRemovalAsync(
        WorkspaceRoot removedWorktree,
        WorkspaceRoot? fallbackSelected,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(removedWorktree);
        if (fallbackSelected is not null &&
            !string.Equals(
                NormalizePath(fallbackSelected.RootPath),
                NormalizePath(removedWorktree.RootPath),
                StringComparison.OrdinalIgnoreCase))
        {
            return await _workspaceQuery.GetStateAsync(fallbackSelected, cancellationToken).ConfigureAwait(false);
        }

        return await _workspaceQuery.GetStateAsync(removedWorktree, cancellationToken).ConfigureAwait(false);
    }

    private static string NormalizePath(string path)
        => Path.GetFullPath(Path.TrimEndingDirectorySeparator(path.Trim()));
}
