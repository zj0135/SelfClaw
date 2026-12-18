using FluentAssertions;
using SelfClaw.Application.Workspace;
using SelfClaw.Core.Interfaces;
using SelfClaw.Core.Models;

namespace SelfClaw.Tests.Application.Workspace;

public sealed class GitWorkspaceWorkbenchServiceTests
{
    [Fact]
    public void ResolveTargetRoot_matches_explicit_path_and_falls_back_to_selected_when_omitted()
    {
        var now = DateTimeOffset.UtcNow;
        var primary = new WorkspaceRoot(Guid.NewGuid(), "Main", @"C:\repo", now, now);
        var worktree = new WorkspaceRoot(Guid.NewGuid(), "WT", @"C:\repo-wt", now, now);
        var service = CreateService();

        service.ResolveTargetRoot([primary, worktree], primary, null).Should().Be(primary);
        service.ResolveTargetRoot([primary, worktree], primary, @"C:\repo-wt\").Should().Be(worktree);

        var unknown = () => service.ResolveTargetRoot([primary, worktree], primary, @"C:\missing");
        unknown.Should().Throw<InvalidOperationException>().WithMessage("*找不到工作树*");
    }

    [Fact]
    public async Task ReleaseWorktreeAsync_validates_checkout_and_owner_then_releases_conversation()
    {
        var now = DateTimeOffset.UtcNow;
        var root = new WorkspaceRoot(Guid.NewGuid(), "WT", @"C:\repo-wt", now, now);
        var conversationId = Guid.NewGuid();
        var store = new FakeGitWorkspaceStore
        {
            Checkout = new GitCheckoutRecord(
                root.Id,
                Guid.NewGuid(),
                true,
                conversationId,
                Guid.NewGuid(),
                "feat/test",
                "main",
                "sha",
                now,
                now)
        };
        var service = CreateService(store: store);

        var state = await service.ReleaseWorktreeAsync(root);

        store.ReleasedConversationIds.Should().Equal(conversationId);
        state.RepositoryRootPath.Should().Be(root.RootPath);
    }

    [Fact]
    public async Task ReadStateAfterWorktreeRemovalAsync_prefers_fallback_selected_root()
    {
        var now = DateTimeOffset.UtcNow;
        var removed = new WorkspaceRoot(Guid.NewGuid(), "WT", @"C:\repo-wt", now, now);
        var fallback = new WorkspaceRoot(Guid.NewGuid(), "Main", @"C:\repo", now, now);
        var query = new FakeGitWorkspaceQuery();
        var service = CreateService(query: query);

        var state = await service.ReadStateAfterWorktreeRemovalAsync(removed, fallback);

        state.RepositoryRootPath.Should().Be(fallback.RootPath);
        query.QueriedRoots.Should().Equal(fallback.Id);
    }

    private static GitWorkspaceWorkbenchService CreateService(
        FakeGitWorkspaceQuery? query = null,
        FakeGitWorkspaceStore? store = null)
        => new(
            query ?? new FakeGitWorkspaceQuery(),
            new FakeGitWorkspaceManager(),
            new FakeGitMergeManager(),
            store ?? new FakeGitWorkspaceStore());

    private sealed class FakeGitWorkspaceQuery : IGitWorkspaceQuery
    {
        public List<Guid> QueriedRoots { get; } = [];

        public Task<GitWorkspaceState> GetStateAsync(WorkspaceRoot workspaceRoot, CancellationToken cancellationToken = default)
        {
            QueriedRoots.Add(workspaceRoot.Id);
            return Task.FromResult(new GitWorkspaceState(
                true, true, null, Guid.NewGuid(), "repo", workspaceRoot.RootPath,
                "main", "sha", false, false, 0, 0, false, null, null, false, [], []));
        }
    }

    private sealed class FakeGitWorkspaceManager : IGitWorkspaceManager
    {
        public Task<ManagedGitWorktreeCreation> CreateManagedWorktreeAsync(WorkspaceRoot sourceWorkspace, Guid conversationId, string prompt, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<GitWorkspaceState> CreateBranchAsync(WorkspaceRoot workspaceRoot, string branchName, string? startPoint = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<GitWorkspaceState> SwitchBranchAsync(WorkspaceRoot workspaceRoot, string branchName, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<GitWorkspaceState> DeleteBranchAsync(WorkspaceRoot workspaceRoot, string branchName, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task RemoveManagedWorktreeAsync(WorkspaceRoot workspaceRoot, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task ForceRemoveManagedWorktreeAsync(WorkspaceRoot workspaceRoot, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class FakeGitMergeManager : IGitMergeManager
    {
        public Task<GitMergeResult> MergeAsync(WorkspaceRoot workspaceRoot, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<GitWorkspaceState> AbortAsync(WorkspaceRoot workspaceRoot, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class FakeGitWorkspaceStore : IGitWorkspaceStore
    {
        public GitCheckoutRecord? Checkout { get; set; }
        public List<Guid> ReleasedConversationIds { get; } = [];

        public Task<GitCheckoutRecord?> GetCheckoutAsync(Guid workspaceRootId, CancellationToken cancellationToken = default)
            => Task.FromResult(Checkout);

        public Task<GitCheckoutRecord?> GetConversationCheckoutAsync(Guid conversationId, CancellationToken cancellationToken = default)
            => Task.FromResult(Checkout);

        public Task SaveAsync(GitRepositoryRecord repository, GitCheckoutRecord checkout, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task ReleaseConversationAsync(Guid conversationId, CancellationToken cancellationToken = default)
        {
            ReleasedConversationIds.Add(conversationId);
            return Task.CompletedTask;
        }

        public Task DeleteCheckoutAsync(Guid workspaceRootId, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }
}
