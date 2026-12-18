using SelfClaw.Core.Interfaces;
using SelfClaw.Desktop.Services.WebView;
using SelfClaw.Presentation.Shell;

namespace SelfClaw.Desktop.Services.Windowing;

/// <summary>
/// WPF/WebView2 implementation of <see cref="IShellNavigationTarget"/> that drives
/// <see cref="ShellViewModel"/> selection and pushes activation intents to the Vue shell.
/// </summary>
internal sealed class DesktopShellNavigationTarget : IShellNavigationTarget
{
    private readonly ShellViewModel _shell;
    private readonly WebViewHostChannel _channel;

    public DesktopShellNavigationTarget(
        ShellViewModel shell,
        WebViewHostChannel channel)
    {
        ArgumentNullException.ThrowIfNull(shell);
        ArgumentNullException.ThrowIfNull(channel);

        _shell = shell;
        _channel = channel;
    }

    public Task EnsureInitializedAsync(CancellationToken cancellationToken = default)
        => _shell.InitializeAsync();

    public async Task OpenConversationAsync(Guid conversationId, CancellationToken cancellationToken = default)
    {
        await _shell.Navigation.SelectConversationAsync(conversationId);
        _channel.PostPush(new { type = "conversation-activated", conversationId });
    }

    public void NotifyConversationUnavailable(Guid conversationId, string errorMessage)
        => _channel.PostPush(new
        {
            type = "operation-result",
            command = "open-conversation",
            ok = false,
            errorCode = "conversation-unavailable",
            error = errorMessage
        });

    public void OpenAutomationRun(Guid runId)
        => _channel.PostPush(new { type = "automation/open-run", runId = runId.ToString("D") });
}
