using System.Text.Json;
using SelfClaw.Application.Workspace;
using SelfClaw.Core.Interfaces;
using SelfClaw.Core.Models;
using SelfClaw.Presentation.Workspace;

namespace SelfClaw.Desktop.WebView.Bridges;

internal sealed class WorkspaceSelectionBridge
{
    private const string WorkspaceTreeMessageType = "workspace-tree/list";

    private readonly IWorkspaceSelectionController _selectionController;
    private readonly IFileDialogService _fileDialogs;
    private readonly WorkspaceWorkbenchService _workbench;

    public WorkspaceSelectionBridge(
        IWorkspaceSelectionController selectionController,
        IFileDialogService fileDialogs,
        WorkspaceWorkbenchService workbench)
    {
        ArgumentNullException.ThrowIfNull(selectionController);
        ArgumentNullException.ThrowIfNull(fileDialogs);
        ArgumentNullException.ThrowIfNull(workbench);

        _selectionController = selectionController;
        _fileDialogs = fileDialogs;
        _workbench = workbench;
    }

    public async Task<object?> TryHandleAsync(
        string type,
        JsonElement payload,
        nint ownerHandle,
        CancellationToken cancellationToken = default)
    {
        if (type is WorkspaceTreeMessageType)
        {
            return await ListWorkspaceTreeAsync(payload, cancellationToken).ConfigureAwait(false);
        }

        if (type is not ("get-workspace-selection" or "select-workspace-root" or "browse-workspace-folder" or "delete-workspace-root"))
        {
            return null;
        }

        var requestId = ReadOptionalString(payload, "requestId");
        try
        {
            switch (type)
            {
                case "get-workspace-selection":
                    if (ReadBoolean(payload, "refresh") || _selectionController.WorkspaceRoots.Count == 0)
                    {
                        await _selectionController.ReloadWorkspaceSelectionAsync();
                    }
                    break;
                case "select-workspace-root":
                    await SelectWorkspaceRootAsync(payload);
                    break;
                case "browse-workspace-folder":
                {
                    var selectedPath = await _fileDialogs.PickWorkspaceFolderAsync(
                        ownerHandle,
                        _workbench.ResolveInitialPickerDirectory(_selectionController.SelectedWorkspaceRoot),
                        cancellationToken);
                    if (string.IsNullOrWhiteSpace(selectedPath))
                    {
                        return await BuildStateResponseAsync(
                            requestId,
                            cancelled: true,
                            cancellationToken: cancellationToken).ConfigureAwait(false);
                    }

                    await _selectionController.SelectOrAddWorkspaceRootAsync(selectedPath);
                    break;
                }
                case "delete-workspace-root":
                {
                    var workspaceRootId = ReadOptionalString(payload, "workspaceRootId");
                    if (Guid.TryParse(workspaceRootId, out var parsedId) && parsedId != Guid.Empty)
                    {
                        await _selectionController.DeleteWorkspaceRootAsync(parsedId);
                    }

                    break;
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            return await BuildStateResponseAsync(requestId, cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            return await BuildStateResponseAsync(requestId, error: exception.Message, cancellationToken: cancellationToken).ConfigureAwait(false);
        }
    }

    public string ResolveWorkspaceRootPath(Guid workspaceRootId)
        => _workbench.ResolveExistingRootPath(_selectionController.WorkspaceRoots, workspaceRootId);

    private async Task SelectWorkspaceRootAsync(JsonElement payload)
    {
        var rootPath = ReadOptionalString(payload, "rootPath");
        if (!string.IsNullOrWhiteSpace(rootPath))
        {
            await _selectionController.SelectOrAddWorkspaceRootAsync(rootPath);
            return;
        }

        var workspaceRootId = ReadOptionalString(payload, "workspaceRootId");
        _selectionController.SelectWorkspaceRoot(
            Guid.TryParse(workspaceRootId, out var parsedWorkspaceRootId)
                ? parsedWorkspaceRootId
                : null);
    }

    private async Task<object> BuildStateResponseAsync(
        string? requestId,
        bool? cancelled = null,
        string? error = null,
        CancellationToken cancellationToken = default)
    {
        var selected = _selectionController.SelectedWorkspaceRoot;
        var roots = _selectionController.WorkspaceRoots;
        var gitState = await _workbench.ResolveGitStateAsync(selected, cancellationToken).ConfigureAwait(false);

        var currentPath = selected?.RootPath;
        var currentIsFallback = false;
        if (string.IsNullOrWhiteSpace(currentPath))
        {
            currentPath = _workbench.ResolveDefaultDirectory();
            currentIsFallback = true;
        }

        return new
        {
            type = "workspace-selection",
            requestId,
            cancelled,
            error,
            current = new
            {
                id = selected?.Id.ToString("D"),
                name = selected?.Name ?? _workbench.ResolveDirectoryDisplayName(currentPath),
                path = currentPath,
                isFallback = currentIsFallback,
                git = gitState,
                repositoryName = gitState?.RepositoryName ?? selected?.GitRepositoryName,
                branchName = gitState?.BranchName ?? selected?.GitBranchName,
                isGitRepository = gitState?.IsRepository == true || selected?.GitRepositoryId is not null,
                isManagedWorktree = gitState?.IsManagedWorktree == true || selected?.IsManagedWorktree == true,
                isDirty = gitState?.IsDirty == true,
                hasMergeConflicts = gitState?.HasMergeConflicts == true
            },
            roots = roots.Select(root => new
            {
                id = root.Id.ToString("D"),
                root.Name,
                path = root.RootPath,
                selected = selected?.Id == root.Id,
                repositoryId = root.GitRepositoryId?.ToString("D"),
                repositoryName = root.GitRepositoryName,
                branchName = root.GitBranchName,
                isManagedWorktree = root.IsManagedWorktree,
                managedConversationId = root.ManagedConversationId?.ToString("D")
            }).ToArray(),
            commonFolders = _workbench.GetCommonFolders()
                .Select(folder => new { id = folder.Id, name = folder.Name, path = folder.Path })
                .ToArray()
        };
    }

    private async Task<object> ListWorkspaceTreeAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        var requestId = ReadOptionalString(payload, "requestId");
        var relativePath = ReadOptionalString(payload, "relativePath");
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var workspaceRootId = Guid.TryParse(ReadOptionalString(payload, "workspaceRootId"), out var parsedId)
                ? parsedId
                : Guid.Empty;
            var listing = await _workbench
                .ListTreeAsync(_selectionController.WorkspaceRoots, workspaceRootId, relativePath, cancellationToken)
                .ConfigureAwait(false);

            return new
            {
                type = WorkspaceTreeMessageType,
                requestId,
                ok = true,
                workspaceRootId = listing.WorkspaceRootId.ToString("D"),
                rootName = listing.RootName,
                rootPath = listing.RootPath,
                relativePath = listing.RelativePath,
                entries = listing.Entries.Select(ToTreeEntry).ToArray(),
                atEntryLimit = listing.AtEntryLimit,
                entryLimit = listing.EntryLimit
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            return new
            {
                type = WorkspaceTreeMessageType,
                requestId,
                ok = false,
                relativePath = relativePath ?? string.Empty,
                error = exception.Message
            };
        }
    }

    private static object ToTreeEntry(WorkspaceFileEntry entry)
    {
        var relativePath = entry.RelativePath.Replace('\\', '/');
        var separatorIndex = relativePath.LastIndexOf('/');
        return new
        {
            name = separatorIndex >= 0 ? relativePath[(separatorIndex + 1)..] : relativePath,
            relativePath,
            entry.IsDirectory,
            entry.SizeBytes
        };
    }

    private static bool ReadBoolean(JsonElement payload, string propertyName)
        => payload.TryGetProperty(propertyName, out var element) &&
           element.ValueKind is JsonValueKind.True or JsonValueKind.False &&
           element.GetBoolean();

    private static string? ReadOptionalString(JsonElement payload, string propertyName)
    {
        if (!payload.TryGetProperty(propertyName, out var element) || element.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        var value = element.GetString();
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }
}
