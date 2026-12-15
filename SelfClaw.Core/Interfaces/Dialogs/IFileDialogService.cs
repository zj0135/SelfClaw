using SelfClaw.Core.Models;

namespace SelfClaw.Core.Interfaces;

public interface IFileDialogService
{
    Task<string?> PickWorkspaceFolderAsync(
        nint ownerHandle,
        string? initialDirectory = null,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<string>> PickImageFilesAsync(
        nint ownerHandle,
        string? initialDirectory = null,
        bool allowMultiple = true,
        CancellationToken cancellationToken = default);

    Task<string?> PickExtensionPackageFileAsync(
        nint ownerHandle,
        ExtensionKind kind,
        CancellationToken cancellationToken = default);
}
