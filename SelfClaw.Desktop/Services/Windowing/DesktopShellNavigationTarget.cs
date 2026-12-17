using SelfClaw.Core.Interfaces;
using SelfClaw.Desktop.Services.WebView;
using SelfClaw.Desktop.ViewModels;

namespace SelfClaw.Desktop.Services.Windowing;

/// <summary>
/// WPF/WebView2 implementation of <see cref="IShellNavigationTarget"/> that drives
/// <see cref="MainWindowViewModel"/> selection and pushes activation intents to the Vue shell.
/// </summary>
internal sealed class DesktopShellNavigationTarget : IShellNavigationTarget
{
    private readonly MainWindowViewModel _viewModel;
    private readonly WebViewHostChannel _channel;

    public DesktopShellNavigationTarget(
        MainWindowViewModel viewModel,
        WebViewHostChannel channel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        ArgumentNullException.ThrowIfNull(channel);

        _viewModel = viewModel;
        _channel = channel;
    }

    public Task EnsureInitializedAsync(CancellationToken cancellationToken = default)
        => _viewModel.InitializeAsync();

    public async Task OpenConversationAsync(Guid conversationId, CancellationToken cancellationToken = default)
    {
        await _viewModel.SelectConversationAsync(conversationId);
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
