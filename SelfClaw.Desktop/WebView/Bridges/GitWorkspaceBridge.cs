using System.Text.Json;
using SelfClaw.Application.Workspace;
using SelfClaw.Core.Models;
using SelfClaw.Presentation.Workspace;

namespace SelfClaw.Desktop.WebView.Bridges;

internal sealed class GitWorkspaceBridge
{
    private readonly IWorkspaceSelectionController _selectionController;
    private readonly GitWorkspaceWorkbenchService _workbench;

    public GitWorkspaceBridge(
        IWorkspaceSelectionController selectionController,
        GitWorkspaceWorkbenchService workbench)
    {
        ArgumentNullException.ThrowIfNull(selectionController);
        ArgumentNullException.ThrowIfNull(workbench);
        _selectionController = selectionController;
        _workbench = workbench;
    }

    public async Task<object?> TryHandleAsync(
        string type,
        JsonElement payload,
        CancellationToken cancellationToken = default)
    {
        if (type is not (
            "get-git-state" or
            "git-create-branch" or
            "git-switch-branch" or
            "git-delete-branch" or
            "git-merge" or
            "git-abort-merge" or
            "git-remove-worktree" or
            "git-force-remove-worktree" or
            "git-release-worktree"))
        {
            return null;
        }

        var requestId = ReadOptionalString(payload, "requestId");
        try
        {
            var workspaceRoot = _workbench.ResolveTargetRoot(
                _selectionController.WorkspaceRoots,
                _selectionController.SelectedWorkspaceRoot,
                ReadOptionalString(payload, "workspaceRootPath"));

            GitWorkspaceState state;
            switch (type)
            {
                case "get-git-state":
                    state = await _workbench.GetStateAsync(workspaceRoot, cancellationToken);
                    break;
                case "git-create-branch":
                    state = await _workbench.CreateBranchAsync(
                        workspaceRoot,
                        ReadRequiredString(payload, "branchName"),
                        ReadOptionalString(payload, "startPoint"),
                        cancellationToken);
                    await _selectionController.ReloadWorkspaceSelectionAsync();
                    break;
                case "git-switch-branch":
                    state = await _workbench.SwitchBranchAsync(
                        workspaceRoot,
                        ReadRequiredString(payload, "branchName"),
                        cancellationToken);
                    await _selectionController.ReloadWorkspaceSelectionAsync();
                    break;
                case "git-delete-branch":
                    state = await _workbench.DeleteBranchAsync(
                        workspaceRoot,
                        ReadRequiredString(payload, "branchName"),
                        cancellationToken);
                    await _selectionController.ReloadWorkspaceSelectionAsync();
                    break;
                case "git-merge":
                {
                    var result = await _workbench.MergeAsync(workspaceRoot, cancellationToken);
                    return BuildResponse(
                        requestId,
                        result.State,
                        !result.Succeeded && !result.HasConflicts ? result.Message : null,
                        result.Message,
                        result.HasConflicts,
                        result.Succeeded && !result.HasConflicts);
                }
                case "git-abort-merge":
                    state = await _workbench.AbortMergeAsync(workspaceRoot, cancellationToken);
                    break;
                case "git-remove-worktree":
                case "git-force-remove-worktree":
                    await _workbench.RemoveManagedWorktreeAsync(
                        workspaceRoot,
                        force: type == "git-force-remove-worktree",
                        cancellationToken);
                    await _selectionController.ReloadWorkspaceSelectionAsync();
                    state = await _workbench.ReadStateAfterWorktreeRemovalAsync(
                        workspaceRoot,
                        _selectionController.SelectedWorkspaceRoot,
                        cancellationToken);
                    break;
                case "git-release-worktree":
                    state = await _workbench.ReleaseWorktreeAsync(workspaceRoot, cancellationToken);
                    break;
                default:
                    throw new InvalidOperationException("Unsupported Git operation.");
            }

            return BuildResponse(requestId, state, null, null, state.HasMergeConflicts, true);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            return BuildResponse(requestId, null, exception.Message, null, false, false);
        }
    }

    private static object BuildResponse(
        string? requestId,
        GitWorkspaceState? state,
        string? error,
        string? message,
        bool hasConflicts,
        bool succeeded)
        => new
        {
            type = "git-state",
            requestId,
            succeeded,
            error,
            message,
            hasConflicts,
            state
        };

    private static string ReadRequiredString(JsonElement payload, string propertyName)
        => ReadOptionalString(payload, propertyName)
            ?? throw new ArgumentException($"The {propertyName} value is required.", propertyName);

    private static string? ReadOptionalString(JsonElement payload, string propertyName)
    {
        if (!payload.TryGetProperty(propertyName, out var element) || element.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        var value = element.GetString();
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }
}
