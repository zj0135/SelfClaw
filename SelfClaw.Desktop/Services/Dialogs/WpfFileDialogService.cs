using SelfClaw.Core.Interfaces;
using SelfClaw.Core.Models;
using Forms = System.Windows.Forms;

namespace SelfClaw.Desktop.Services.Dialogs;

internal sealed class WpfFileDialogService : IFileDialogService
{
    private readonly IUiDispatcher _dispatcher;

    public WpfFileDialogService(IUiDispatcher dispatcher)
    {
        ArgumentNullException.ThrowIfNull(dispatcher);
        _dispatcher = dispatcher;
    }

    public Task<string?> PickWorkspaceFolderAsync(
        nint ownerHandle,
        string? initialDirectory = null,
        CancellationToken cancellationToken = default)
        => RunOnUiThreadAsync(
            () => ShowWorkspaceFolderDialog(ownerHandle, initialDirectory),
            cancellationToken);

    public Task<IReadOnlyList<string>> PickImageFilesAsync(
        nint ownerHandle,
        string? initialDirectory = null,
        bool allowMultiple = true,
        CancellationToken cancellationToken = default)
        => RunOnUiThreadAsync(
            () => ShowImageFilesDialog(ownerHandle, initialDirectory, allowMultiple),
            cancellationToken);

    public Task<string?> PickExtensionPackageFileAsync(
        nint ownerHandle,
        ExtensionKind kind,
        CancellationToken cancellationToken = default)
        => RunOnUiThreadAsync(
            () => ShowExtensionPackageDialog(ownerHandle, kind),
            cancellationToken);

    private Task<T> RunOnUiThreadAsync<T>(Func<T> callback, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return _dispatcher.CheckAccess()
            ? Task.FromResult(callback())
            : _dispatcher.InvokeAsync(callback, cancellationToken);
    }

    private static string? ShowWorkspaceFolderDialog(nint ownerHandle, string? initialDirectory)
    {
        using var dialog = new Forms.FolderBrowserDialog
        {
            Description = "选择工作目录",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = true
        };
        if (!string.IsNullOrWhiteSpace(initialDirectory))
        {
            dialog.InitialDirectory = initialDirectory;
        }

        var result = ShowDialog(dialog, ownerHandle);
        return result == Forms.DialogResult.OK && !string.IsNullOrWhiteSpace(dialog.SelectedPath)
            ? dialog.SelectedPath
            : null;
    }

    private static IReadOnlyList<string> ShowImageFilesDialog(
        nint ownerHandle,
        string? initialDirectory,
        bool allowMultiple)
    {
        using var dialog = new Forms.OpenFileDialog
        {
            Title = "添加图片",
            Multiselect = allowMultiple,
            CheckFileExists = true,
            CheckPathExists = true,
            Filter = "图片 (*.png;*.jpg;*.jpeg;*.webp;*.gif)|*.png;*.jpg;*.jpeg;*.webp;*.gif"
        };
        if (!string.IsNullOrWhiteSpace(initialDirectory))
        {
            dialog.InitialDirectory = initialDirectory;
        }

        // The host passes the WebView's own HWND; WinForms is the only dialog family that accepts a bare
        // handle, keeping every native file/folder dialog parented to the active window.
        var result = ShowDialog(dialog, ownerHandle);
        return result == Forms.DialogResult.OK ? dialog.FileNames : [];
    }

    private static string? ShowExtensionPackageDialog(nint ownerHandle, ExtensionKind kind)
    {
        using var dialog = new Forms.OpenFileDialog
        {
            AddExtension = true,
            CheckFileExists = true,
            CheckPathExists = true,
            Multiselect = false,
            Title = kind == ExtensionKind.Skill ? "导入技能" : "导入插件",
            Filter = kind == ExtensionKind.Skill
                ? "技能包 (*.zip;*.selfclaw-skill;SKILL.md)|*.zip;*.selfclaw-skill;SKILL.md|所有文件 (*.*)|*.*"
                : "插件包 (*.zip;*.selfclaw-plugin)|*.zip;*.selfclaw-plugin|所有文件 (*.*)|*.*"
        };

        var result = ShowDialog(dialog, ownerHandle);
        return result == Forms.DialogResult.OK && !string.IsNullOrWhiteSpace(dialog.FileName)
            ? dialog.FileName
            : null;
    }

    private static Forms.DialogResult ShowDialog(Forms.CommonDialog dialog, nint ownerHandle)
        => ownerHandle != 0
            ? dialog.ShowDialog(new WindowHandleWrapper(ownerHandle))
            : dialog.ShowDialog();

    private sealed class WindowHandleWrapper(nint handle) : Forms.IWin32Window
    {
        public nint Handle { get; } = handle;
    }
}
