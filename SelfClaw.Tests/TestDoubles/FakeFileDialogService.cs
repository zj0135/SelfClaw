using SelfClaw.Core.Interfaces;
using SelfClaw.Core.Models;

namespace SelfClaw.Tests.TestDoubles;

internal sealed class FakeFileDialogService : IFileDialogService
{
    public string? WorkspaceFolder { get; set; }

    public List<string> ImageFiles { get; set; } = [];

    public string? ExtensionPackageFile { get; set; }

    public int WorkspaceFolderCalls { get; private set; }

    public int ImageFileCalls { get; private set; }

    public int ExtensionPackageCalls { get; private set; }

    public nint LastOwnerHandle { get; private set; }

    public string? LastInitialDirectory { get; private set; }

    public bool LastAllowMultiple { get; private set; }

    public ExtensionKind? LastExtensionKind { get; private set; }

    public Task<string?> PickWorkspaceFolderAsync(
        nint ownerHandle,
        string? initialDirectory = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        WorkspaceFolderCalls++;
        LastOwnerHandle = ownerHandle;
        LastInitialDirectory = initialDirectory;
        return Task.FromResult(WorkspaceFolder);
    }

    public Task<IReadOnlyList<string>> PickImageFilesAsync(
        nint ownerHandle,
        string? initialDirectory = null,
        bool allowMultiple = true,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ImageFileCalls++;
        LastOwnerHandle = ownerHandle;
        LastInitialDirectory = initialDirectory;
        LastAllowMultiple = allowMultiple;
        return Task.FromResult<IReadOnlyList<string>>(ImageFiles);
    }

    public Task<string?> PickExtensionPackageFileAsync(
        nint ownerHandle,
        ExtensionKind kind,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ExtensionPackageCalls++;
        LastOwnerHandle = ownerHandle;
        LastExtensionKind = kind;
        return Task.FromResult(ExtensionPackageFile);
    }
}
