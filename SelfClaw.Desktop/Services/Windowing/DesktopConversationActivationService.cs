using Microsoft.Extensions.Logging;
using SelfClaw.Core.Interfaces;
using SelfClaw.Core.Models;
using SelfClaw.Desktop.Services.WebView;
using SelfClaw.Desktop.ViewModels;

namespace SelfClaw.Desktop.Services.Windowing;

internal sealed class DesktopConversationActivationService
{
    private readonly MainWindowViewModel _viewModel;
    private readonly IConversationRepository _conversations;
    private readonly WebViewHostChannel _channel;
    private readonly IShellActivationTarget _shellTarget;
    private readonly IUiDispatcher _dispatcher;
    private readonly ILogger<DesktopConversationActivationService> _logger;
    private int _generation;

    public DesktopConversationActivationService(
        MainWindowViewModel viewModel,
        IConversationRepository conversations,
        WebViewHostChannel channel,
        IShellActivationTarget shellTarget,
        IUiDispatcher dispatcher,
        ILogger<DesktopConversationActivationService> logger)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        ArgumentNullException.ThrowIfNull(conversations);
        ArgumentNullException.ThrowIfNull(channel);
        ArgumentNullException.ThrowIfNull(shellTarget);
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(logger);

        _viewModel = viewModel;
        _conversations = conversations;
        _channel = channel;
        _shellTarget = shellTarget;
        _dispatcher = dispatcher;
        _logger = logger;
    }

    public async Task<bool> ActivateAsync(Guid? conversationId = null)
    {
        if (_dispatcher.IsShuttingDown) return false;
        if (!_dispatcher.CheckAccess())
            return await (await _dispatcher.InvokeAsync(() => ActivateAsync(conversationId)));
        var generation = ++_generation;
        _shellTarget.RestoreMainWindow();
        if (conversationId is not Guid id) return true;
        try
        {
            await _viewModel.InitializeAsync();
            var conversation = await _conversations.GetConversationAsync(id)
                ?? throw new InvalidOperationException("该会话已删除，无法打开。");
            var parentId = conversation.Kind == ConversationKind.Subagent ? conversation.ParentConversationId : conversation.Id;
            if (parentId is not Guid target) throw new InvalidOperationException("该通知没有可打开的交互会话。");
            if (generation != _generation) return false;
            await _viewModel.SelectConversationAsync(target);
            _channel.PostPush(new { type = "conversation-activated", conversationId = target });
            return true;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Could not activate conversation {ConversationId}.", conversationId);
            _channel.PostPush(new { type = "operation-result", command = "open-conversation", ok = false,
                errorCode = "conversation-unavailable", error = exception.Message });
            return false;
        }
    }

    /// <summary>
    /// Brings the shell forward and asks it to switch to the automation view with the given run open. The
    /// view switch happens in Vue; the host only restores the window and pushes the intent.
    /// </summary>
    public async Task<bool> ActivateAutomationAsync(Guid runId)
    {
        if (_dispatcher.IsShuttingDown) return false;
        if (!_dispatcher.CheckAccess())
            return await (await _dispatcher.InvokeAsync(() => ActivateAutomationAsync(runId)));
        _shellTarget.RestoreMainWindow();
        _channel.PostPush(new { type = "automation/open-run", runId = runId.ToString("D") });
        return true;
    }
}
